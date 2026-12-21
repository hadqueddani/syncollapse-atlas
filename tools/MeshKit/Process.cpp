#include "MeshWire.h"

namespace atlas {
enum Option : u32 {
    Deduplicate=1, Border=2, Normals=4, PreserveUV=8, Attributes=16,
    Cache=32, Overdraw=64, Fetch=128, Folds=256, Trim=512
};

static void removeUnused(std::vector<Vertex>& v,std::vector<u32>& indices) {
    std::vector<u32> map(v.size(),~0u);
    for(u32 i:indices)map[i]=1;
    size_t n=0;
    for(size_t i=0;i<v.size();i++)if(map[i]!=~0u){v[n]=v[i];map[i]=u32(n++);}
    v.resize(n);
    for(u32& i:indices)i=map[i];
}

void process(){
    u32 vc=get<u32>(),ic=get<u32>(),channels=get<u32>(),target=get<u32>(),flags=get<u32>();
    float error=get<float>();
    check(vc>=3 && vc<=maxVerts && ic>0 && ic%3==0 && ic<=maxTriangles*3,Limit);
    check(channels<128 && flags<1024 && target>0 && target<=ic/3 && error>=0 && error<=1);
    auto v=readn<Vertex>(vc);
    auto indices=readn<u32>(ic);
    auto locks=readn<unsigned char>(vc);
    for(const auto& vertex:v)finite(vertex);
    for(u32 i:indices)check(i<vc,BadIndex);
    for(auto value:locks)check(value<=7);
    if(flags&Trim){
        size_t n=0;
        for(size_t i=0;i<indices.size();i+=3){
            u32 a=indices[i],b=indices[i+1],c=indices[i+2];
            double u[3],w[3];
            for(int k=0;k<3;k++){u[k]=double(v[b].p[k])-v[a].p[k];w[k]=double(v[c].p[k])-v[a].p[k];}
            if(u[1]*w[2]==u[2]*w[1] && u[2]*w[0]==u[0]*w[2] && u[0]*w[1]==u[1]*w[0])continue;
            indices[n++]=a;indices[n++]=b;indices[n++]=c;
        }
        check(n>0,NoFaces);
        indices.resize(n);
    }
    if(flags&Deduplicate){
        // All attributes participate in the binary key. Split vertices across UV seams,
        // hard normals, color boundaries and opposite tangent signs remain distinct.
        std::vector<u32> remap(v.size());
        size_t n=meshopt_generateVertexRemap(remap.data(),indices.data(),indices.size(),v.data(),v.size(),sizeof(Vertex));
        std::vector<Vertex> merged(n);
        std::vector<unsigned char> combined(n);
        for(size_t i=0;i<v.size();i++)if(remap[i]!=~0u){
            merged[remap[i]]=v[i];combined[remap[i]]|=locks[i];
        }
        for(u32& i:indices)i=remap[i];
        v.swap(merged);locks.swap(combined);
    }
    const size_t sourceCount=v.size();
    float achieved=0;
    if(target*3<indices.size()){
        float weights[19]={};
        auto assign=[&](size_t at,size_t n,float weight){std::fill(weights+at,weights+at+n,weight);};
        if((channels&Normal) && (flags&Normals))assign(0,3,0.45f);
        if((channels&Tangent) && (flags&Attributes))assign(3,4,0.12f);
        for(int i=0;i<4;i++)
            if((channels&(UV<<i)) && (flags&PreserveUV))assign(7+i*2,2,0.4f);
        if((channels&Color) && (flags&Attributes))assign(15,4,0.3f);
        u32 options=meshopt_SimplifyErrorClamped;
        if(flags&Border)options|=meshopt_SimplifyLockBorder;
        if(flags&Folds)options|=meshopt_SimplifyPreserveFolds;
        if(!(flags&(Normals|PreserveUV|Attributes)))options|=meshopt_SimplifyPermissive;
        std::vector<u32> reduced(indices.size());
        size_t n=meshopt_simplifyWithAttributes(reduced.data(),indices.data(),indices.size(),
            v[0].p,v.size(),sizeof(Vertex),v[0].normal,sizeof(Vertex),weights,19,locks.data(),
            size_t(target)*3,error,options,&achieved);
        // A collapse can overshoot by a pair of faces on a closed component. Never discard a part.
        if(n>=3){reduced.resize(n);indices.swap(reduced);}
        else achieved=0;
    }
    if(flags&Cache)meshopt_optimizeVertexCache(indices.data(),indices.data(),indices.size(),v.size());
    if(flags&Overdraw)meshopt_optimizeOverdraw(indices.data(),indices.data(),indices.size(),
        v[0].p,v.size(),sizeof(Vertex),1.05f);
    if(flags&Fetch)v.resize(meshopt_optimizeVertexFetch(v.data(),indices.data(),indices.size(),v.data(),v.size(),sizeof(Vertex)));
    else removeUnused(v,indices);
    check(v.size()>=1 && indices.size()>=3 && std::isfinite(achieved),InvalidModel);
    put(u32(v.size()));put(u32(indices.size()));put(achieved);put(u32(sourceCount));
    send(v);send(indices);
}

// Byte-oriented codec used by the glTF bufferView extension, with an explicit version
// and no lossy operation on the transport. Quantization is a separate export setting.
void codec(bool encode){
    u32 mode=get<u32>(),stride=get<u32>(),count=get<u32>(),filter=get<u32>();
    check(mode<=2 && stride>0 && count>0 && filter<=4);
    check(mode==0?(stride<=256 && stride%4==0):((stride==4 || stride==2) && (mode==2 || count%3==0) && !filter));
    size_t n=size_t(stride)*count;
    check(n<=512ull*MiB && count<=maxTriangles*3,Limit);
    auto input=blob(640*MiB);
    bytes output;
    if(encode){
        check(input.size()==n && !filter);
        size_t size=0;
        if(mode==0){
            output.resize(meshopt_encodeVertexBufferBound(count,stride));
            size=meshopt_encodeVertexBufferLevel(output.data(),output.size(),input.data(),count,stride,2,0);
        } else {
            std::vector<u32> indices(count);
            u32 maxIndex=0;
            for(size_t i=0;i<count;i++){
                memcpy(&indices[i],&input[i*stride],stride);
                check(indices[i]<maxVerts,BadIndex);
                maxIndex=std::max(maxIndex,indices[i]);
            }
            output.resize(mode==1?meshopt_encodeIndexBufferBound(count,maxIndex+1):meshopt_encodeIndexSequenceBound(count,maxIndex+1));
            size=mode==1?meshopt_encodeIndexBuffer(output.data(),output.size(),indices.data(),count):
                meshopt_encodeIndexSequence(output.data(),output.size(),indices.data(),count);
        }
        check(size>0,BadCodec);
        output.resize(size);
    } else {
        check(input.size()>0,BadCodec);
        output.resize(n);
        int code=mode==0?meshopt_decodeVertexBuffer(output.data(),count,stride,input.data(),input.size()):
            mode==1?meshopt_decodeIndexBuffer(output.data(),count,stride,input.data(),input.size()):
            meshopt_decodeIndexSequence(output.data(),count,stride,input.data(),input.size());
        check(code==0,BadCodec);
        if(filter==1){check(stride==4 || stride==8);meshopt_decodeFilterOct(output.data(),count,stride);}
        if(filter==2){check(stride==8);meshopt_decodeFilterQuat(output.data(),count,stride);}
        if(filter==3)meshopt_decodeFilterExp(output.data(),count,stride);
        if(filter==4){check(stride==4 || stride==8);meshopt_decodeFilterColor(output.data(),count,stride);}
    }
    put(u32(output.size()));send(output);
}
}
