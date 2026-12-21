using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class EngineeringBook
{
    public static EngineeringBook Performance(ReportOptions options,FrameSeries data,FrameSummary m,
        FrameBudget budget,PerformanceFinding[] findings,PerformanceComparison[]? comparisons=null)
    {
        var b=new EngineeringBook("Performance",options,"Frame analysis","Análisis de fotogramas");
        b.FrameTables(data,m,budget,findings,comparisons??[]);
        return b;
    }

    void FrameTables(FrameSeries data,FrameSummary m,FrameBudget budget,PerformanceFinding[] findings,
        PerformanceComparison[] comparisons)
    {
        var h=data.Capture.Header;
        var d=data.Device;
        Detail("Session","Sesión",Caption(data.Capture));
        Detail("Time (UTC)","Fecha (UTC)",Date(h.Utc));
        Detail("Origin","Origen",Origin(h.Origin));
        Detail("Unity","Unity",UnityVersion(h.Unity));
        Detail("Platform","Plataforma",Platform(h.Platform));
        Detail("CPU","CPU",Alias(d.Cpu));
        Detail("GPU","GPU",Alias(d.Gpu));
        Detail("RAM (MiB)","RAM (MiB)",d.RamMiB);
        Detail("Screen","Pantalla",$"{d.Width} × {d.Height} · {d.RefreshHz} Hz");
        Detail("VSync","VSync",d.Vsync);
        Detail("FPS limit","Límite de FPS",d.Target);
        Detail("Frame budget (ms)","Presupuesto (ms)",budget.Milliseconds);
        Detail("First frame","Primer fotograma",data[m.Span.Start,FrameMetric.Frame]);
        Detail("Last frame","Último fotograma",data[m.Span.End-1,FrameMetric.Frame]);
        Highlight("Frames","Fotogramas",m.Span.Count);
        Highlight("Mean FPS","FPS promedio",m.AverageFps is double fps?Math.Round(fps,2):null);
        Highlight("P95 (ms)","P95 (ms)",m.P95);
        Detail("Minimum FPS","FPS mínimos",m.MinimumFps);
        Detail("Maximum FPS","FPS máximos",m.MaximumFps);
        Detail("1% low","1% bajo",m.Low1);
        Detail("0.1% low","0,1% bajo",m.Low01);
        Detail("P50 (ms)","P50 (ms)",m.P50);
        Detail("P90 (ms)","P90 (ms)",m.P90);
        Detail("P99 (ms)","P99 (ms)",m.P99);
        Detail("P99.9 (ms)","P99,9 (ms)",m.P999);
        Detail("Mean (ms)","Promedio (ms)",m.MeanMs);
        Detail("Standard deviation (ms)","Desviación estándar (ms)",m.StdDevMs);
        Detail("Outside target (%)","Fuera del objetivo (%)",m.OverPercent);
        Detail("Stutters","Tirones",m.Span.Count>=20?m.Stutters:null);
        Detail("Memory growth (B)","Crecimiento de memoria (B)",m.MemoryGrowth);
        Detail("Dropped records","Registros perdidos",data.Capture.Issues);
        if(h.Synthetic)Limits.Add(T("Synthetic session.","Sesión sintética."));
        if(d.Timing=="Latest")Limits.Add(T("Frame Timing Manager reports with a delay. Do not attribute a specific GPU sample to an event.",
            "Frame Timing Manager informa con retraso. Evita asociar una muestra concreta de GPU a un evento."));
        Limits.Add(T("Nearest rank percentiles. Low FPS is the inverse mean duration of the slowest tail, at least five frames.",
            "Percentiles por rango más próximo. Los FPS bajos usan el inverso de la duración media de los fotogramas más lentos, con un mínimo de cinco."));
        Limits.Add(T("Event timing and observed assets do not establish causality. Counter measurements depend on the device and recorder.",
            "El momento de un evento y los recursos observados no demuestran causalidad. Los contadores dependen del equipo y del grabador."));
        var frame=F("frame","Frame","Fotograma");
        var time=F("seconds","Time (s)","Instante (s)");
        var counter=F("metric","Counter","Contador");
        Table("metrics","Counters","Contadores",[counter,F("unit","Unit","Unidad"),F("coverage","Samples","Muestras"),
            F("mean","Mean","Media"),F("min","Minimum","Mínimo"),F("max","Maximum","Máximo"),F("limit","Limit","Límite"),F("over","Over","Excesos")],
            Enum.GetValues<FrameMetric>().Skip(1).Select(k=>R(L.FrameLabel(k),
                k is >=FrameMetric.FrameUs and <=FrameMetric.GpuUs or >=FrameMetric.LoadUs?"µs":
                k is >=FrameMetric.Used and <=FrameMetric.GcAlloc or FrameMetric.Graphics?"B":"#",
                m[k]?.Count,m[k]?.Mean,m[k]?.Minimum,m[k]?.Maximum,budget.Limit(k),budget.Limit(k).HasValue?m[k]?.Exceeded:null)));
        Table("findings","Evidence and next checks","Evidencia y comprobaciones",[Kind,Conf,frame,time,counter,
            F("observed","Observed","Observado"),F("threshold","Threshold","Umbral"),F("hits","Hits","Casos"),F("method","Interpretation","Interpretación")],
            findings.Select(f=>R(L.Signal(f.Problem),L.Certainty(f.Confidence),data[f.At,FrameMetric.Frame],data.SecondsAt(f.At),
                L.FrameLabel(f.Metric),L.Counter(f.Metric,f.Observed),L.Counter(f.Metric,f.Threshold),f.Hits,L.Interpretation(f.Problem))));
        Table("peaks","Slow frames (up to 256)","Fotogramas lentos (hasta 256)",[frame,time,F("ms","Duration (ms)","Duración (ms)"),
            F("scene","Scene","Escena")],m.Peaks.Select(i=>R(data[i,FrameMetric.Frame],data.SecondsAt(i),
                data[i,FrameMetric.FrameUs]/1000d,Alias(data.SceneAt(i)))));
        Table("events","Markers and observations","Marcadores y observaciones",[Kind,time,F("label","Label","Etiqueta"),
            F("scene","Scene","Escena"),PathColumn],data.Events.Where(e=>e.Index>=m.Span.Start && e.Index<m.Span.End)
            .Select(e=>R(e.Type.ToString(),data.SecondsAt(e.Index),Alias(e.Detail),Alias(e.Scene),Alias(e.Path))));
        if(comparisons.Length>0)
            Table("comparisons","Session changes","Cambios entre sesiones",[F("base","Reference","Referencia"),F("fps","Δ FPS","Δ FPS"),
                F("ms","Δ ms","Δ ms"),F("p95","Δ P95","Δ P95"),F("p99","Δ P99","Δ P99"),F("bytes","Δ RAM (B)","Δ RAM (B)"),
                F("gc","Δ GC (B)","Δ GC (B)"),F("warnings","Warnings","Advertencias")],
                comparisons.Select(c=>R(Alias(c.BaseId.ToString()),c.Fps,c.MeanMs,c.P95,c.P99,c.PeakMemory,c.GcAlloc,
                    string.Join(" · ",c.Differences.Select(L.ComparisonWarning)))));
        Bars("Longest frames","Fotogramas más largos",m.Peaks.Take(12).Select(i=>
            new Bar("#"+data[i,FrameMetric.Frame],data.Raw(i,FrameMetric.FrameUs),L.Counter(FrameMetric.FrameUs,data[i,FrameMetric.FrameUs]))));
    }
}
