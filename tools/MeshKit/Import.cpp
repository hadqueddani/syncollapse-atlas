#include "MeshWire.h"
#include "ufbx.h"
#include <memory>

namespace atlas {
static void text(ufbx_string name){
    check(name.length<=32768,Limit);
    put(u32(name.length));send(name.data,name.length);
}
static float unit(ufbx_real v){
    check(std::isfinite(v),InvalidModel);return std::clamp(float(v),0.0f,1.0f);
}
static void copy(float* output,ufbx_vec3 v){output[0]=float(v.x);output[1]=float(v.y);output[2]=float(v.z);}
static void color(float* output,ufbx_vec4 v){for(int i=0;i<4;i++)output[i]=unit(v.v[i]);}
static float orientation(ufbx_vec3 n,ufbx_vec3 t,ufbx_vec3 b){
    double dot=(n.y*t.z-n.z*t.y)*b.x+(n.z*t.x-n.x*t.z)*b.y+(n.x*t.y-n.y*t.x)*b.z;
    return dot>=0.0?1.0f:-1.0f;
}
static int32_t slot(ufbx_texture* texture){
    if(texture && texture->file_textures.count)texture=texture->file_textures.data[0];
    return texture?int32_t(texture->typed_id):-1;
}
static void outputMaterial(const ufbx_material* material) {
    auto& pbr=material->pbr;
    const auto& base=pbr.base_color.has_value?pbr.base_color:material->fbx.diffuse_color;
    text(material->name);
    put(base.has_value?unit(base.value_vec4.x):1.f);
    put(base.has_value?unit(base.value_vec4.y):1.f);
    put(base.has_value?unit(base.value_vec4.z):1.f);
    put(pbr.opacity.has_value?unit(pbr.opacity.value_real):1.f);
    put(pbr.metalness.has_value?unit(pbr.metalness.value_real):0.f);
    put(pbr.roughness.has_value?unit(pbr.roughness.value_real):0.7f);
    auto* file=pbr.base_color.texture?pbr.base_color.texture:material->fbx.diffuse_color.texture;
    put(slot(file));
    put(slot(pbr.normal_map.texture));
    put(slot(pbr.ambient_occlusion.texture));
    put(slot(pbr.emission_color.texture));
    auto emit=pbr.emission_color.value_vec4;
    put(unit(emit.x));put(unit(emit.y));put(unit(emit.z));
    put(u32(material->textures.count));
}

static void outputPart(const ufbx_node* node,const ufbx_mesh* mesh,const ufbx_mesh_part& part){
    if(!part.num_triangles)return;
    const auto world=node->geometry_to_world;
    const auto normals=ufbx_matrix_for_normals(&world);
    const double determinant=ufbx_matrix_determinant(&world);
    check(std::isfinite(determinant),InvalidModel);
    unsigned flags=0;
    if(mesh->vertex_normal.exists)flags|=Normal;
    if(mesh->vertex_tangent.exists)flags|=Tangent;
    if(mesh->vertex_color.exists)flags|=Color;
    for(int i=0;i<4;i++)if(i<mesh->uv_sets.count && mesh->uv_sets.data[i].vertex_uv.exists)flags|=(UV<<i);
    if(mesh->vertex_uv.exists)flags|=UV;

    struct Corner{Vertex vertex;u32 source;};
    static_assert(sizeof(Corner)==92);
    std::vector<Corner> corners;
    corners.reserve(part.num_triangles*3);
    std::vector<u32> faceIndices;
    for(auto faceIndex:part.face_indices){
        check(faceIndex<mesh->faces.count,BadIndex);
        auto face=mesh->faces.data[faceIndex];
        if(face.num_indices<3)continue;
        check(face.num_indices<=65536,Limit);
        faceIndices.resize(size_t(face.num_indices-2)*3);
        auto triangles=ufbx_triangulate_face(faceIndices.data(),faceIndices.size(),mesh,face);
        check(triangles==face.num_indices-2,InvalidModel);
        if(determinant<0)
            for(size_t j=0;j<faceIndices.size();j+=3)std::swap(faceIndices[j+1],faceIndices[j+2]);
        for(auto i:faceIndices){
            check(i<mesh->num_indices && i<mesh->vertex_indices.count,BadIndex);
            Corner c{};
            c.source=mesh->vertex_indices.data[i];
            Vertex& v=c.vertex;
            auto p=ufbx_get_vertex_vec3(&mesh->vertex_position,i);
            copy(v.p,ufbx_transform_position(&world,p));
            ufbx_vec3 n{};
            if(flags&Normal){
                n=ufbx_vec3_normalize(ufbx_transform_direction(&normals,ufbx_get_vertex_vec3(&mesh->vertex_normal,i)));
                copy(v.normal,n);
            }
            if(flags&Tangent){
                auto t=ufbx_vec3_normalize(ufbx_transform_direction(&world,ufbx_get_vertex_vec3(&mesh->vertex_tangent,i)));
                copy(v.tangent,t);
                // Our texture origin follows glTF. Flipping V reverses the bitangent.
                v.tangent[3]=-1;
                if(mesh->vertex_bitangent.exists){
                    auto b=ufbx_transform_direction(&world,ufbx_get_vertex_vec3(&mesh->vertex_bitangent,i));
                    v.tangent[3]=-orientation(n,t,b);
                }
            }
            if(flags&Color)color(v.color,ufbx_get_vertex_vec4(&mesh->vertex_color,i));
            for(int k=0;k<4;k++)if(flags&(UV<<k)){
                auto uv=ufbx_get_vertex_vec2(k==0?&mesh->vertex_uv:&mesh->uv_sets.data[k].vertex_uv,i);
                v.uv[k][0]=float(uv.x);v.uv[k][1]=1.f-float(uv.y);
            }
            finite(v);
            corners.push_back(c);
        }
    }
    check(corners.size()==part.num_triangles*3,InvalidModel);
    std::vector<u32> indices(corners.size());
    size_t count=meshopt_generateVertexRemap(indices.data(),nullptr,corners.size(),corners.data(),corners.size(),sizeof(Corner));
    check(count>0 && count<=maxVerts,Limit);
    std::vector<Vertex> vertices(count);
    for(size_t i=0;i<corners.size();i++)vertices[indices[i]]=corners[i].vertex;
    const auto& materials=node->materials.count?node->materials:mesh->materials;
    auto slot=part.index<materials.count?materials.data[part.index]:nullptr;
    text(node->name.length?node->name:mesh->name);
    put(slot?int32_t(slot->typed_id):int32_t(-1));
    put(u32(flags));
    put(u32(std::abs(determinant)<1e-14?2:determinant<0?1:0));
    put(u32(vertices.size()));put(u32(indices.size()));
    send(vertices);send(indices);
}

void loadScene(){
    u32 kind=get<u32>();
    check(kind<=1);
    auto model=blob(512*MiB);
    auto mtl=blob(16*MiB);
    check(!model.empty());
    ufbx_load_opts options{};
    options.temp_allocator.memory_limit=512*MiB;
    options.result_allocator.memory_limit=920*MiB;
    options.node_depth_limit=256;
    options.file_format=kind?UFBX_FILE_FORMAT_FBX:UFBX_FILE_FORMAT_OBJ;
    options.index_error_handling=UFBX_INDEX_ERROR_HANDLING_ABORT_LOADING;
    options.obj_unit_meters=1.0;
    options.obj_axes=ufbx_axes_right_handed_y_up;
    options.obj_split_groups=true;
    options.obj_mtl_data={mtl.data(),mtl.size()};
    options.target_axes=ufbx_axes_right_handed_y_up;
    options.target_unit_meters=1.0;
    options.use_blender_pbr_material=true;
    options.load_external_files=false;
    options.ignore_missing_external_files=true;
    ufbx_error error{};
    std::unique_ptr<ufbx_scene,decltype(&ufbx_free_scene)> scene(
        ufbx_load_memory(model.data(),model.size(),&options,&error),ufbx_free_scene);
    if(!scene){
        if(error.type==UFBX_ERROR_BAD_INDEX)throw BadIndex;
        if(error.type==UFBX_ERROR_MEMORY_LIMIT || error.type==UFBX_ERROR_ALLOCATION_LIMIT)throw Limit;
        throw InvalidModel;
    }
    bytes().swap(model);bytes().swap(mtl);
    check(scene->textures.count<=4096 && scene->materials.count<=16384,Limit);
    size_t count=0,total=0,src=0,weights=0,layerExtras=0;
    bool other=scene->line_curves.count || scene->nurbs_curves.count || scene->nurbs_surfaces.count;
    for(auto* skin:scene->skin_deformers)weights+=skin->weights.count;
    for(auto* node:scene->nodes)if(const auto* mesh=node->mesh){
        src+=mesh->num_vertices;
        other|=mesh->num_line_faces>0 || mesh->num_point_faces>0;
        if(mesh->uv_sets.count>4 || mesh->color_sets.count>1)layerExtras++;
        for(const auto& part:mesh->material_parts)if(part.num_triangles){
            count++;total+=part.num_triangles;
            check(total<=maxTriangles && src<=maxTriangles*3 && count<=16384,Limit);
        }
    }
    check(count>0,NoFaces);
    put(u32(count));put(u32(scene->materials.count));put(u32(scene->textures.count));
    put(u32(scene->bones.count));put(u32(scene->skin_deformers.count));put(u32(weights));
    put(u32(scene->blend_shapes.count));put(u32(scene->anim_stacks.count));put(u32(scene->anim_curves.count));
    put(u32(scene->metadata.warnings.count));put(u32(src));put(u32(layerExtras));put(u32(other));
    for(auto* material:scene->materials)outputMaterial(material);
    size_t embedded=0;
    for(auto* texture:scene->textures){
        text(texture->relative_filename.length?texture->relative_filename:texture->filename);
        put(u32(texture->wrap_u==UFBX_WRAP_CLAMP?33071:10497));
        put(u32(texture->wrap_v==UFBX_WRAP_CLAMP?33071:10497));
        auto data=texture->content;
        embedded+=data.size;
        check(data.size<=64*MiB && embedded<=192*MiB,Limit);
        put(u32(data.size));send(data.data,data.size);
    }
    for(auto* node:scene->nodes)if(auto* mesh=node->mesh)
        for(const auto& part:mesh->material_parts)outputPart(node,mesh,part);
}
}
