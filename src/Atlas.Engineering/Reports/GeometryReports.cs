using Atlas.Optimizer.Geometry;

namespace Atlas.Engineering;

public sealed partial class EngineeringBook
{
    public static EngineeringBook GeometryComparison(GeometryPair pair,SurfaceDeviation? deviation,ReportOptions options)
    {
        var b=new EngineeringBook("model-diff",options,"3D model comparison","Comparación de modelos 3D");
        b.Highlight("Triangle change (%)","Cambio en triángulos (%)",pair.TriangleChange);
        b.Highlight("Input change (B)","Cambio en disco (B)",pair.InputChange);
        b.Highlight("Buffer change (B)","Cambio en memoria (B)",pair.BufferChange);
        b.Limits.Add(b.T("Models are compared in their loaded coordinate systems. Error values come from samples and are not an upper bound.",
            "Se comparan los sistemas de coordenadas de los modelos cargados. El error es una estimación muestreada sin cota superior garantizada."));
        if(deviation!=null)
        {
            b.Detail("Samples","Muestras",deviation.Samples);
            b.Detail("RMS","RMS",deviation.Rms);
            b.Detail("Peak distance","Distancia máxima",deviation.Peak);
        }
        if(pair.ExportedLevel is { } level)
            b.Detail("Simplification (ms)","Reducción (ms)",level.SimplificationMs);
        b.Table("models","Models","Modelos",[b.Kind,b.PathColumn,b.SourceBytes,b.Bytes,b.F("buffers","Buffer estimate (B)","Búferes (B)"),
            b.F("vertices","Vertices","Vértices"),b.F("triangles","Triangles","Triángulos"),b.F("channels","Channels","Canales"),
            b.F("materials","Materials","Materiales"),b.F("issues","Geometry checks","Revisión geométrica")],
            new[]{pair.A,pair.B}.Select((m,i)=>R(i==0?"A":"B",b.Alias(m.Asset.Path),m.Asset.FileBytes,m.Asset.TotalBytes,
                m.Asset.BufferBytes,m.Asset.VertexCount,m.Asset.TriangleCount,m.Asset.Channels.ToString(),m.Asset.Materials.Length,
                string.Join(", ",m.Findings.Select(x=>x.Issue).Distinct()))));
        return b;
    }

    public static EngineeringBook Geometry(MeshJob[] jobs, MeshInspection? source, MeshReduction? preview, ReportOptions options)
    {
        var b = new EngineeringBook("geometry",options,"Mesh Optimizer","Optimización 3D");
        b.GeometryTables(jobs,source,preview);
        return b;
    }
    void GeometryTables(MeshJob[] jobs,MeshInspection? source,MeshReduction? preview)
    {
        Limits.Add(T("Buffer estimates use uncompressed attributes. Screen height is a fraction. Simplifier error is relative to the mesh scale. Compare shading in the destination.",
            "Los búferes se estiman sin comprimir. La altura es una fracción de la pantalla. El error de reducción es relativo a la escala de la malla. Verifica el sombreado en el destino."));
        var triangles=F("triangles","Triangles","Triángulos");
        var vertices=F("vertices","Vertices","Vértices");
        var buffers=F("buffers","Mesh buffers (B)","Búferes (B)");
        var channels=F("channels","Channels","Canales");
        var part=F("part","Part","Pieza");
        var error=F("relativeError","Relative error","Error relativo");
        var level=F("level","LOD","LOD");
        var target=F("target","Target","Objetivo");
        var locked=F("locked","Protected vertices","Vértices protegidos");
        if (source!=null)
        {
            var asset=source.Asset;
            Highlight("Triangles","Triángulos",asset.TriangleCount);
            Highlight("Vertices","Vértices",asset.VertexCount);
            Highlight("Parts","Piezas",asset.Parts.Length);
            Detail("Source","Origen",Alias(asset.Path));
            Detail("Input (B)","Entrada (B)",asset.TotalBytes);
            Detail("Materials","Materiales",asset.Materials.Length);
            Detail("Textures","Texturas",asset.Textures.Length);
            Detail("Animated","Con animación",asset.Features.Animated);
            Table("parts","Geometry","Geometría",[part,F("name","Name","Nombre"),triangles,vertices,buffers,channels,
                F("material","Material","Material"),F("uv","UV sets","Canales UV"),F("open","Open edges","Aristas abiertas")],
                asset.Parts.Select((p,i)=>R(i+1,Alias(p.Name),p.Triangles,p.Vertices.Length,p.BufferBytes,p.Channels.ToString(),
                    p.Material<0?null:Alias(asset.Materials[p.Material].Name),p.UvCount,source.Topology[i].OpenEdges)));
            Table("issues","Checks","Revisión",[part,Kind,F("count","Count","Cantidad")],
                source.Findings.Select(x=>R(x.Part<0?null:x.Part+1,x.Issue.ToString(),x.Count)));
            Bars("Triangles by part","Triángulos por pieza",asset.Parts.OrderByDescending(p=>p.Triangles)
                .Select(p=>new Bar(Alias(p.Name),p.Triangles,p.Triangles.ToString("N0",L.Culture))));
            if (preview!=null)
                Table("preview","Preview before encoding","Vista previa antes de codificar",
                    [level,target,triangles,vertices,buffers,channels,error,locked,TimeTaken],
                    [R(preview.Level<0?null:preview.Level,preview.Target,preview.Model.TriangleCount,preview.Model.VertexCount,
                        preview.Model.BufferBytes,preview.Model.Channels.ToString(),preview.RelativeError,preview.LockedVertices,preview.ProcessingMs)]);
        }
        if (jobs.Length == 0) return;
        Highlight("Jobs","Tareas",jobs.Length);
        Highlight("Verified exports","Exportaciones verificadas",jobs.Count(x=>x.Verified));
        Highlight("Output (B)","Salida (B)",jobs.Sum(x=>x.Verified?x.Output!.Bytes:0L));
        var id=F("job","Job","Tarea");
        Table("jobs","Model jobs","Tareas 3D",[id,Timestamp,PathColumn,State,Kind,Config,SizeBefore,SizeAfter,triangles,vertices,channels,
            F("destination","Output folder","Destino"),TimeTaken,F("error","Issue","Problema")],jobs.Select(j=>
                R(Alias(j.Id),Date(j.Updated),Alias(j.Source.Path),j.Status.ToString(),j.Options.Format.ToString(),j.Options.Preset.ToString(),
                    j.Source.Bytes,j.Output?.Bytes,j.Source.Triangles,j.Source.Vertices,j.Source.Channels.ToString(),Alias(j.Destination),j.Output?.ElapsedMs,j.Error)));
        Table("outputs","Verified levels","Niveles verificados",[id,level,target,triangles,vertices,buffers,Bytes,SizeAfter,locked,error,
            F("screenHeight","Screen height","Altura relativa"),F("distance","Reference distance","Distancia de referencia"),TimeTaken],
            jobs.Where(j=>j.Verified).SelectMany(j=>j.Output!.Levels.Select(m=>R(Alias(j.Id),m.Level<0?null:m.Level,m.Target,
                m.Triangles,m.Vertices,m.BufferBytes,m.FileBytes,m.BundleBytes,m.Locked,m.RelativeError,m.Transition,m.ReferenceDistance,m.SimplificationMs))));
    }
}
