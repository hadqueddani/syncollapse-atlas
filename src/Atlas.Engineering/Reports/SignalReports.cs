namespace Atlas.Engineering;

public sealed partial class EngineeringLanguage
{
    public string FindingTitle(Advice item)=>item.Frame is {} f?Signal(f.Finding.Problem):Name(item.Rule);
    public string FrameFacts(FrameSignal f)
    {
        var s=f.Finding;
        return FrameLabel(s.Metric)+"  ·  "+Counter(s.Metric,s.Observed)+"  ·  "+s.Hits.ToString("N0",Culture)+
            (s.Hits==1?T(" case"," caso"):T(" cases"," casos"));
    }
    public string SourceCoverage(ModelSurvey s)=>T("Measured","Medidos")+"  "+s.Measured+" / "+s.Available+
        "  ·  "+T("Skipped","Omitidos")+"  "+(s.Rows.Length-s.Measured);
    public string ModelLimit=>T("Smart Optimization checks up to "+OptimizationAnalysis.SmartModels+" of the largest supported models. Use Asset Intelligence → 3D for the full list.",
        "Optimización revisa hasta "+OptimizationAnalysis.SmartModels+" de los modelos compatibles de mayor tamaño. Abre Uso de recursos → 3D para la lista completa.");
    public string CorrelationLimit=>T("A shared scene is context only. A load or a link does not prove visibility or explain frame time.",
        "Compartir escena solo aporta contexto. Una carga o un vínculo no demuestra visibilidad ni explica el tiempo de fotograma.");
}

public sealed partial class EngineeringBook
{
    string EvidenceId(long? id)=>id==null?"":Alias("session-"+id.Value);
    void SourceCoverage(AnalysisSources data)
    {
        Detail("Graph links","Vínculos del grafo",data.Links);
        Detail("Read gaps","Lagunas de lectura",data.ReadGaps);
        Detail("Unresolved loads","Cargas sin resolver",data.DynamicGaps);
        if(data.Performance!=null)
        {
            Detail("Performance session","Sesión de rendimiento",EvidenceId(data.Performance));
            Detail("FPS target","Objetivo de FPS",data.Budget?.Target);
            Detail("Over budget allowed (%)","Exceso permitido (%)",data.Budget?.AllowedOver);
        }
        if(data.Models is {} models)
        {
            if(models.Limited)Limits.Add(L.ModelLimit);
            AddSurvey(models);
        }
    }
    void SignalRows(Advice[] items)
    {
        if(!items.Any(a=>a.Frame!=null || a.Geometry!=null))return;
        Limits.Add(L.CorrelationLimit);
        var id=F("id","ID","ID");
        var scene=F("scene","Scene","Escena");
        var session=F("session","Session","Sesión");
        var frame=F("frame","Frame","Fotograma");
        var historical=F("historical","Historical","Histórico");
        if(items.Any(a=>a.Frame!=null))
        {
            Table("frameSignals","Frame signals","Señales por fotograma",[id,session,scene,frame,
                F("signal","Signal","Señal"),F("metric","Metric","Métrica"),F("observed","Value","Valor"),
                F("limit","Threshold","Umbral"),F("hits","Cases","Casos"),Conf,F("recorded","Recorded","Registrados"),
                F("inferred","Inferred","Inferidos"),historical,F("partial","Limited","Parcial"),F("why","Interpretation","Interpretación")],
                items.Where(a=>a.Frame!=null).Select(a=>
                {
                    var f=a.Frame!;
                    var s=f.Finding;
                    return R(Alias(a.Id),EvidenceId(f.Visit.Session),Alias(f.Visit.Scene),f.Visit.Number,L.Signal(s.Problem),
                        L.FrameLabel(s.Metric),L.Counter(s.Metric,s.Observed),L.Counter(s.Metric,s.Threshold),s.Hits,
                        L.Usage(s.Confidence),f.Recorded,f.Inferred,f.Historical,f.Limited,L.Interpretation(s.Problem));
                }));
        }
        if(items.Any(a=>a.Geometry!=null))
        {
            Table("modelSignals","Models to review","Modelos para revisar",[id,PathColumn,State,
                F("vertices","Vertices","Vértices"),F("vertexLimit","Vertex target","Objetivo de vértices"),
                F("triangles","Triangles","Triángulos"),F("buffers","Source buffers (B)","Búferes de origen (B)"),
                F("links","Incoming","Entrantes"),F("shared","Shared","Compartido"),
                F("objects","Imported objects","Objetos importados"),Cpu,Gpu,session,frame,scene,Conf,historical],
                items.Where(a=>a.Geometry!=null).Select(a=>
                {
                    var g=a.Geometry!;
                    return R(Alias(a.Id),Alias(a.Path),L.Usage(g.Usage),g.Source.Vertices,g.VertexLimit,g.Source.Triangles,
                        g.Source.BufferBytes,g.Incoming,g.Shared,g.Objects,g.EstimatedCpu,g.EstimatedGpu,
                        EvidenceId(g.Visit?.Session),g.Visit?.Number,Alias(g.Visit?.Scene),
                        g.Association is {} association?L.Usage(association):"",g.Visit==null?null:g.Historical);
                }));
        }
    }
}
