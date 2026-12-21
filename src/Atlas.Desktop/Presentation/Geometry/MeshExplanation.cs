using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class Words
{
    public string Advice(GeometryIssue issue) => issue switch
    {
        GeometryIssue.MissingNormals => T("Flat shading is approximate. Rebuild normals if hard edges are intentional.",
            "El sombreado plano es aproximado. Recalcula las normales si buscas aristas marcadas."),
        GeometryIssue.InvalidNormals or GeometryIssue.OpposedNormals or GeometryIssue.InvalidTangents =>
            T("Review winding, smoothing groups and tangent space at the marked samples.",
              "Revisa el orden de los índices, los grupos de suavizado y las tangentes en las muestras."),
        GeometryIssue.MissingUv or GeometryIssue.UnboundUv =>
            T("A textured material needs the referenced UV channel. Check the mapping in the source authoring tool.",
              "Los materiales con textura necesitan el canal UV correspondiente. Revisa el mapeado en la herramienta de origen."),
        GeometryIssue.UvSeams => T("Shared positions have different UVs. Preserving seams helps avoid texture tears.",
            "Hay posiciones compartidas con UV diferentes. Protege las costuras para reducir cortes en la textura."),
        GeometryIssue.RepeatedVertices => T("All stored attributes match. Merge identical vertices if the surfaces can share indices.",
            "Coinciden todos los atributos. Une vértices idénticos si las superficies pueden compartir índices."),
        GeometryIssue.UnusedVertices => T("These vertices have no triangle indices. Check the remapped buffers after conversion.",
            "Estos vértices carecen de índices de triángulo. Revisa los búferes resultantes."),
        GeometryIssue.DegenerateFaces => T("Near-zero area can disturb shading. Inspect before dropping faces.",
            "El área casi nula puede alterar el sombreado. Revisa las caras antes de quitarlas."),
        GeometryIssue.RepeatedFaces or GeometryIssue.RepeatedPart => T("Coincident faces can flicker. Confirm whether layering is intentional.",
            "Las caras coincidentes pueden parpadear. Confirma si las capas son intencionales."),
        GeometryIssue.NonManifold => T("More than two faces meet at an edge. These vertices are locked during simplification.",
            "Más de dos caras comparten arista. Estos vértices se fijan durante la reducción."),
        GeometryIssue.InconsistentWinding => T("Adjacent faces follow the same edge direction. Inspect backfaces before export.",
            "Caras contiguas recorren la arista en la misma dirección. Inspecciona los reversos antes de exportar."),
        GeometryIssue.ReflectedTransform => T("A mirrored transform was baked. Inspect face direction and lighting.",
            "Se aplicó una transformación reflejada. Revisa la orientación y la iluminación."),
        GeometryIssue.SingularTransform => MediaError("mesh-transform"),
        GeometryIssue.HighDensity => T("This part has at least 150,000 triangles. Compare LODs at the intended viewing size.",
            "La pieza tiene al menos 150 000 triángulos. Compara los LOD al tamaño de visualización previsto."),
        GeometryIssue.RepeatedMaterial or GeometryIssue.SharedMaterial =>
            T("Check whether separate material slots or draw calls are necessary. Keep independently animated objects separate.",
              "Comprueba si necesitas ranuras o llamadas de dibujo distintas. Conserva separados los objetos animados por separado."),
        GeometryIssue.MissingImage or GeometryIssue.MissingLibrary => MediaError("mesh-texture"),
        GeometryIssue.ApproximateMaterial => T("The studio view approximates the material. Inspect the exported maps and shading in the destination.",
            "La vista de estudio aproxima el material. Comprueba los mapas y el sombreado en el destino."),
        GeometryIssue.BakedScene => T("Static node transforms are applied. The original hierarchy will not be exported.",
            "Se aplicaron las transformaciones estáticas. La jerarquía original no se exportará."),
        GeometryIssue.Animated => MediaError("mesh-animated"),
        GeometryIssue.ExtraChannels => MediaError("mesh-channels"),
        GeometryIssue.OtherPrimitives => MediaError("mesh-primitives"),
        GeometryIssue.InvalidColors => T("A vertex color exceeds the normalized range. Check HDR data in the original.",
            "Un color de vértice supera el intervalo normalizado. Revisa los datos HDR del original."),
        _ => T("The format reader reported warnings. Check materials, axes and units before conversion.",
               "El lector del formato registró avisos. Revisa materiales, ejes y unidades antes de convertir.")
    };
}

public sealed record GeometryCheck(MeshFinding Item, Words L)
{
    public string Label => L.MeshName(Item.Issue);
    public string Info => L.Advice(Item.Issue);
    public string Count => Item.Count.ToString("N0");
    public string Place => (Item.Part >= 0 ? "#" + (Item.Part+1) : "") +
        (Item.RelatedPart >= 0 ? " ↔ #" + (Item.RelatedPart+1) : "") +
        (Item.Material >= 0 ? " M" + (Item.Material+1) : "");
    public bool Locatable => Item.Part >= 0;
}

public sealed record GeometryLock(ProtectedRegion Item)
{
    public string Label => Item.Radius == 0 ? "#" + (Item.Part+1) :
        $"#{Item.Part+1}    r {Item.Radius:G3}   ·   ({Item.X:G3}, {Item.Y:G3}, {Item.Z:G3})";
}
