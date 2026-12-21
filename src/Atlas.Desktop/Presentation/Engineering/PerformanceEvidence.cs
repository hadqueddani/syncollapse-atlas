using Atlas.Engineering;
using Atlas.Core;

namespace Atlas.Desktop;

public sealed partial class PerformanceModel
{
    public string SearchMarkers=>T("Find a marker, scene or asset","Buscar marcador, escena o recurso");
    public bool EventTab=>Tabular && tab==3;

    string EventName(PerformanceEventType type)=>type switch
    {
        PerformanceEventType.Scene=>T("Scene","Escena"),PerformanceEventType.Asset=>T("Load observed","Carga observada"),
        PerformanceEventType.Resident=>T("In memory","En memoria"),PerformanceEventType.Loading=>T("Loading","Carga"),
        PerformanceEventType.Shader=>"Shader",PerformanceEventType.Unload=>T("Unloaded","Descarga"),
        PerformanceEventType.Quality=>T("Settings","Ajustes"),PerformanceEventType.Gap=>T("Gap","Salto"),
        _=>T("Marker","Marcador")
    };

    protected override async Task Refilter(CancellationToken ct)
    {
        if(Series is not {} s || Summary is not {} m || !Here)return;
        if(tab==1)
        {
            Table.Set(L,T("Counter and coverage","Contador y cobertura"),T("Mean","Media"),T("Peak","Pico"),
                T("Over limit","Excesos"),Enum.GetValues<FrameMetric>().Skip(1).ToArray(),k=>new(k,E.FrameLabel(k),
                    m[k] is {} v?$"{v.Count:N0} / {m.Span.Count:N0}":T("Unavailable","Sin dato"),
                    E.Counter(k,m[k]?.Mean),E.Counter(k,m[k]?.Maximum),Budget.Limit(k)!=null?m[k]?.Exceeded.ToString("N0")??"—":"—","Performance"));
        }
        else if(tab==2)
        {
            Table.Set(L,T("Evidence","Evidencia"),T("Cases","Casos"),T("At","Instante"),
                T("Observed","Medido"),Findings,f=>new(f,E.Signal(f.Problem),E.Certainty(f.Confidence),
                f.Hits.ToString("N0"),Number(s.SecondsAt(f.At)," s"),E.Counter(f.Metric,f.Observed),"Diagnostics"),
                emptyLabel:T("No signal met its evidence threshold for this interval.","Ninguna señal alcanzó el umbral de evidencia en el intervalo."));
        }
        else if(tab==3)
        {
            string term=Find.Trim();
            var range=Range;
            var rows=await Task.Run(()=>s.Events.Where(e=>e.Index>=range.Start && (e.Index<range.End ||
                e.Index==s.Count && range.End==s.Count) && (Matches(e.Detail,term) || Matches(e.Path,term) || Matches(e.Scene,term)))
                .ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            if(!Here || tab!=3 || Series!=s)return;
            Table.Set(L,T("Observation","Observación"),T("Type","Tipo"),T("Scene","Escena"),T("Time","Instante"),rows,
                e=>new(e,e.Detail,e.Path,EventName(e.Type),e.Scene,Number(s.SecondsAt(e.Index)," s"),e.Path==""?"Info":FileIcon(e.Path)));
        }
        else if(tab==4)
        {
            Table.Set(L,T("Reference","Referencia"),"Δ FPS","Δ P95","Δ RAM",Comparisons,c=>new(c,
                c.BaseId==c.CurrentId?$"A  {c.Baseline.Span.Start}–{c.Baseline.Span.End-1}":Captures.FirstOrDefault(x=>x.Id==c.BaseId)?.Label??"#"+c.BaseId,
                c.Comparable?c.Regression?T("Regression","Regresión"):c.Improvement?T("Improved","Mejora"):T("Mixed or stable","Mixto o estable"):
                    string.Join(" · ",c.Differences.Select(E.ComparisonWarning)),Delta(c.Fps),Delta(c.P95," ms"),E.Delta(c.PeakMemory),"Compare"),
                emptyLabel:T("Add a session or pin interval A on the timeline.","Añade una sesión o fija el intervalo A en la cronología."));
        }
        else FrameInspector();
    }

    protected override void Select(EvidenceRow? row)
    {
        if(Series is not {} data || Summary is not {} m || row==null){FrameInspector();return;}
        PageButton Jump(int i)=>Link(T("Inspect frame","Ver fotograma"),"Performance",async()=>
        {
            tab=0;at=Math.Clamp(i,0,data.Count-1);
            if(at<Window.Start || at>=Window.End)Window=FrameSpan.All(data);
            await ProjectAsync(VisibleToken);
        },true);
        switch(row.Data)
        {
            case FrameMetric metric:
                string name=(data.Device.Counters??[]).FirstOrDefault(n=>n.StartsWith((int)metric+"=",StringComparison.Ordinal))??"";
                Inspect(row.Name,name==""?row.Subtitle:name[(name.IndexOf('=')+1)..],"Performance",Title,[
                    new(T("Samples","Muestras"),row.Subtitle), new(T("Minimum","Mínimo"),E.Counter(metric,m[metric]?.Minimum)),
                    new(T("Mean","Media"),row.First),new(T("Maximum","Máximo"),row.Second),
                    new(T("Limit","Límite"),E.Counter(metric,Budget.Limit(metric))),new(T("Over","Excesos"),row.Third)],
                    [Accuracy],m[metric] is {} summary?[Jump(summary.PeakIndex),SceneLink(FrameVisit.At(data,summary.PeakIndex))]:[]);
                break;
            case PerformanceFinding f:
                var evidence=new List<DetailField>{new(T("Interval","Intervalo"),RangeText),new(T("Time","Instante"),row.Second),
                    new(E.FrameLabel(f.Metric),row.Third,true),new(T("Threshold","Umbral"),E.Counter(f.Metric,f.Threshold)),
                    new(T("Cases","Casos"),row.First)};
                evidence.AddRange(f.Related.Select(k=>new DetailField(E.FrameLabel(k),E.Counter(k,data[f.At,k]))));
                Inspect(row.Name,row.Subtitle,"Diagnostics",Title,evidence,[E.Interpretation(f.Problem),Accuracy],
                    [Jump(f.At),SceneLink(FrameVisit.At(data,f.At)),..ContextLinks()]);
                break;
            case PerformanceEvent e:
                Inspect(e.Detail,e.Path,row.Icon,EventName(e.Type),[
                    new(T("Time","Instante"),row.Third),new(T("Scene","Escena"),e.Scene),new("GUID",e.Guid),new("fileID",e.FileId?.ToString()??"—")],
                    [T("An observed object may be resident without being drawn. Unobserved assets may still be used.",
                       "Un objeto residente puede no dibujarse. Otros recursos pueden usarse fuera de la sesión.")],
                    [Jump(e.Index),..FileLinks(e.Path)]);
                break;
            case PerformanceComparison c:
                Inspect(row.Name,row.Subtitle,"Compare",Title,[
                    new("Δ FPS",row.First),new("Δ ms",Delta(c.MeanMs," ms")),new("Δ P50",Delta(c.P50," ms")),new("Δ P90",Delta(c.P90," ms")),
                    new("Δ P95",row.Second),new("Δ P99",Delta(c.P99," ms")),new("Δ P99.9",Delta(c.P999," ms")),
                    new("Δ RAM",row.Third),new("Δ GC",Delta(c.GcAlloc," B")),
                    new(T("Reference","Referencia"),$"{Number(c.Baseline.AverageFps)} FPS · {c.Baseline.Seconds:0.##} s"),
                    new(T("Current","Actual"),$"{Number(c.Current.AverageFps)} FPS · {c.Current.Seconds:0.##} s")],
                    [c.Comparable?T("Review when frame time worsens by over 5% or P95 by over 10%.","Revisar si el tiempo medio empeora más del 5% o P95 más del 10%."):
                    T("Conditions differ. These deltas alone cannot establish a regression.","Las condiciones son distintas. Estas variaciones no demuestran una regresión.")],
                    ContextLinks());
                break;
        }
    }
}
