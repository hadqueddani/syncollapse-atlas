using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class EngineeringLanguage
{
    public string Usage(Enum value)=>value switch
    {
        UsageState.ConfirmedUsed=>T("Confirmed used","Uso confirmado"),
        UsageState.Referenced=>T("Referenced","Referenciado"),
        UsageState.RuntimeObserved=>T("Runtime observed","Observado"),
        UsageState.DynamicallyReferenced=>T("Dynamic link","Carga dinámica"),
        UsageState.IncludedInBuild=>T("In build","En compilación"),
        UsageState.EditorOnly=>T("Editor only","Solo editor"),
        UsageState.PotentiallyUnused=>T("Possibly unused","Posible desuso"),
        UsageState.UnresolvedUsage=>T("Unresolved usage","Uso incierto"),
        UsageState.Excluded=>T("Excluded","Excluido"),
        UsageState.MissingReference=>T("Missing reference","Referencia ausente"),
        UsageSignal.Scene=>T("Enabled build scene","Escena habilitada"),
        UsageSignal.Preloaded=>T("Preloaded asset","Recurso precargado"),
        UsageSignal.Settings=>T("Project settings","Configuración del proyecto"),
        UsageSignal.Resources=>T("Resources key","Clave de Resources"),
        UsageSignal.Streaming=>T("StreamingAssets","StreamingAssets"),
        UsageSignal.Bundle=>T("AssetBundle name","Nombre del AssetBundle"),
        UsageSignal.Address=>T("Addressable content","Contenido de Addressables"),
        UsageSignal.Plugin=>T("Plugin content","Contenido de plugin"),
        UsageSignal.Code=>T("Compiled script candidate","Posible script compilado"),
        UsageSignal.Assembly=>T("Assembly reference","Referencia de ensamblado"),
        UsageSignal.Localization=>T("Localization content","Contenido de localización"),
        UsageSignal.Package=>T("Package settings","Configuración de paquete"),
        UsageSignal.Custom=>T("Custom root","Raíz personalizada"),
        UsageSignal.External=>T("Registered key","Clave registrada"),
        UsageSignal.AssetDatabase=>T("AssetDatabase","AssetDatabase"),
        UsageSignal.Serialized=>T("Serialized reference","Referencia serializada"),
        UsageSignal.Config=>T("Configuration key","Clave de configuración"),
        UsageSignal.Load=>T("Resolved loader","Cargador identificado"),
        UsageSignal.Build=>T("Packed asset","Recurso empaquetado"),
        UsageSignal.Observed=>T("Observed in session","Observado en sesión"),
        UsageSignal.Resident=>T("Memory inventory","Inventario de memoria"),
        UsageSignal.Missing=>T("Target outside the index","Destino fuera del índice"),
        UsageSignal.Ambiguous=>T("Conflicting identifiers","Identificadores ambiguos"),
        UsageSignal.ReadGap=>T("Insufficient coverage","Cobertura insuficiente"),
        UsageSignal.Dynamic=>T("Unknown loader key","Clave dinámica sin resolver"),
        UsageSignal.Inactive=>T("Conditional reference","Referencia condicionada"),
        UsageSignal.Editor=>T("Editor scope","Ámbito del editor"),
        UsageSignal.Excluded=>T("Excluded by filter","Excluido por filtro"),
        UsageSignal.Unreachable=>T("No indexed entry path","Sin ruta de entrada en el índice"),
        UsageSignal.Historical=>T("Historical or synthetic","Histórico o sintético"),
        UsageSignal.Reachable=>T("Reachable from an entry point","Alcanzable desde una entrada"),
        UsageSignal.Incoming=>T("Has incoming links","Recibe referencias"),
        UsageSignal.Cycle=>T("Cycle","Ciclo"),
        UsageSignal.SubAsset=>T("Subasset fileID","fileID de subrecurso"),
        SimilarityKind.Sha256=>T("Identical SHA-256","SHA-256 idéntico"),
        SimilarityKind.Pixels=>T("Similar image","Imagen similar"),
        SimilarityKind.Resampled=>T("Different resolution","Otra resolución"),
        SimilarityKind.Sound=>T("Similar sound","Sonido similar"),
        SimilarityKind.Shape=>T("Similar geometry","Geometría similar"),
        Confidence.Confirmed=>T("Confirmed","Confirmado"),
        Confidence.Inferred=>T("Inferred","Inferido"),
        Confidence.Uncertain=>T("Uncertain","Incierto"),
        _=>Name(value)
    };
    public string BufferScope=>T("Source vertices and indices use the decoded layout. Runtime memory, visibility and GPU cost depend on the importer and scene.",
        "Vértices e índices según la geometría decodificada. La memoria en ejecución, la visibilidad y el coste de GPU dependen de la importación y de la escena.");
    public string EvidenceLimit=>T("An absent link is not proof of disuse. Check custom loaders, platform variants and other scenes before changing assets.",
        "La falta de referencias no demuestra desuso. Revisa los cargadores, plataformas y demás escenas antes de cambiar recursos.");
    public string SimilarityLimit=>T("Only SHA-256 pairs match byte for byte. Other results are nearest candidates by colour, sound spectrum (up to 90 s) or geometry.",
        "Solo los pares SHA-256 coinciden byte a byte. Los demás son candidatos por color, espectro de sonido (hasta 90 s) o geometría.");
}

public sealed partial class EngineeringBook
{
    public static EngineeringBook Usage(UsageGraph graph,SimilarityResult? matches,ReportOptions options,ModelSurvey? survey=null,FrameResources? visit=null)
    {
        var b=new EngineeringBook("usage",options,"Asset Intelligence","Uso de recursos");
        b.UsageTables(graph,matches);
        if(survey!=null)b.AddSurvey(survey);
        if(visit!=null)b.AddVisit(visit);
        return b;
    }
    void AddVisit(FrameResources resources)
    {
        var visit=resources.Visit;
        Detail("Selected session","Sesión elegida",Alias("session-"+visit.Session));
        Detail("Selected frame","Fotograma seleccionado",visit.Number);
        Detail("Scene","Escena",Alias(visit.Scene));
        Detail("Sample range (exclusive end)","Intervalo de muestras (fin excluido)",$"{visit.Start} – {visit.End}");
        Detail("Limited scene results","Resultados de escena limitados",L.Yes(resources.Limited));
        Limits.Add(T("Links and loads in one scene visit are context. They do not prove visibility, draw cost or the cause of a slow frame.",
            "Las cargas y vínculos de una visita aportan contexto. No demuestran visibilidad, coste de dibujo ni la causa de un fotograma lento."));
        Table("visit","Scene resources","Recursos de escena",[PathColumn,Conf,F("depth","Depth","Nivel"),
            F("via","Via","Origen inmediato"),F("eventAsset","Source event","Evento de origen"),F("index","Event sample","Muestra"),
            F("later","After frame","Posterior al fotograma"),F("historical","Historical","Histórico")],
            resources.Assets.Select(x=>R(Alias(x.Asset.Path),L.Usage(x.Confidence),x.Depth,Alias(x.Via?.Source.Path),
                Alias(x.Witness.Asset.Path),x.Witness.Index,x.Witness.Index>visit.Index,x.Historical)));
    }

    void AddSurvey(ModelSurvey survey)
    {
        Limits.Add(L.BufferScope);
        Detail("Supported models","Modelos compatibles",survey.Available);
        Detail("Measured models","Modelos medidos",survey.Measured);
        Detail("Models reused after validation","Modelos reutilizados tras verificación",survey.Reused);
        Table("geometry","Source geometry","Geometría de origen",[PathColumn,
            F("vertices","Vertices","Vértices"),F("triangles","Triangles","Triángulos"),F("parts","Parts","Piezas"),
            F("buffers","Buffer estimate (B)","Estimación de búferes (B)"),F("limited","Read-only reason","Motivo de solo lectura"),
            F("issue","Read issue","Error de lectura")],survey.Rows.Select(m=>
                R(Alias(m.Path),m.Shape?.Vertices,m.Shape?.Triangles,m.Shape?.Parts,m.Shape?.BufferBytes,
                    m.Shape?.ReadOnlyReason,m.Error)));
    }

    void UsageTables(UsageGraph g,SimilarityResult? matches)
    {
        Highlight("Assets","Recursos",g.Assets);
        Highlight("Links","Relaciones",g.Links);
        Highlight("Potential candidates","Posibles candidatos",g.Candidates);
        Highlight("Unresolved loads","Cargas sin resolver",g.DynamicGaps);
        Detail("Read gaps","Errores de lectura",g.ReadGaps);
        Detail("Cycles","Ciclos",g.Components);
        Detail("Indexed at","Índice del",Date(g.Created));
        Detail("Platform","Plataforma",Alias(g.Options.Platform));
        Limits.Add(L.EvidenceLimit);
        Limits.Add(T("Presence during a capture is scoped to its session and scene. A dependency path does not establish runtime frequency.",
            "Las observaciones corresponden a una sesión y escena. Una dependencia no demuestra frecuencia de uso."));
        Bars("Classification","Clasificación",g.Nodes.Where(n=>n.IsAsset).GroupBy(x=>x.State).OrderByDescending(x=>x.Count())
            .Select(x=>new Bar(L.Usage(x.Key),x.Count(),x.Count().ToString("N0",L.Culture))));
        var reason=F("reason","Evidence","Evidencia");
        var line=F("line","Line","Línea");
        var local=F("fileId","fileID","fileID");
        var key=F("guid","GUID","GUID");
        var scene=F("scene","Scene","Escena");
        var session=F("session","Session","Sesión");
        var target=F("target","Target","Destino");
        var detail=F("detail","Detail","Detalle");
        var condition=F("condition","Constraint","Condición");
        Table("assets","Assets","Recursos",[PathColumn,key,Bytes,State,reason,F("root","Entry","Entrada"),
            F("shared","Shared","Compartido"),F("component","Cycle","Ciclo"),F("assembly","Assembly","Ensamblado"),
            F("incoming","Inbound","Entrantes"),F("outgoing","Outbound","Salientes")],g.Nodes.Select(x=>
                R(Alias(x.Path),Alias(x.Guid),x.File.Bytes,L.Usage(x.State),L.Usage(x.Reason),x.EntryPoint,x.Shared,
                    x.Cycle>0?x.Cycle:null,Alias(x.Assembly),x.Incoming.Count,x.Outgoing.Count)));
        Table("links","Links","Relaciones",[PathColumn,target,reason,detail,Conf,F("active","Active","Activo"),condition,line,local],
            g.Nodes.SelectMany(x=>x.Outgoing).Select(x=>R(Alias(x.Source.Path),Alias(x.Target.Path),L.Usage(x.Evidence.Signal),
                Alias(x.Evidence.Detail),L.Usage(x.Evidence.Confidence),x.Enabled,Alias(x.Evidence.Constraint),
                x.Evidence.Line>0?x.Evidence.Line:null,Private?null:x.Evidence.FileId)));
        Table("proof","Evidence","Evidencias",[PathColumn,reason,detail,Conf,condition,line,local,session,scene],
            g.Nodes.SelectMany(x=>x.Evidence.Select(e=>R(Alias(x.Path),L.Usage(e.Signal),Alias(e.Detail),L.Usage(e.Confidence),
                Alias(e.Constraint),e.Line>0?e.Line:null,Private?null:e.FileId,e.Session==null?"":Alias("session-"+e.Session),Alias(e.Scene)))));
        Table("observed","Captured use","Uso registrado",[PathColumn,session,scene,detail,F("index","Sample","Muestra"),Timestamp,
            F("historical","Historical","Histórico")],g.Observations.Select(o=>R(Alias(o.Asset.Path),Alias("session-"+o.Capture.Id),
            Alias(o.Scene),Alias(o.Detail),o.Index,Date(o.Capture.Header.Utc),o.Historical)));
        if(matches==null)return;
        Limits.Add(L.SimilarityLimit);
        Detail("Sampled files","Archivos muestreados",matches.Analyzed);
        Detail("Candidate pool limited","Candidatos limitados",L.Yes(matches.Limited));
        Table("similar","Similarity","Similitud",[PathColumn,target,Kind,F("score","Score","Similitud"),
            F("distinctGuids","Distinct GUIDs","GUID distintos"),F("digest","SHA-256","SHA-256")],
            matches.Pairs.Select(p=>R(Alias(p.A),Alias(p.B),L.Usage(p.Kind),p.Score,p.DifferentGuids,Alias(p.Hash))));
        Table("skipped","Skipped files","Archivos omitidos",[PathColumn,reason],matches.Skipped.Select(x=>R(Alias(x.Path),x.Reason)));
    }
}
