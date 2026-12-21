using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;
using static Atlas.Engineering.FrameMetric;

namespace Atlas.Desktop;

public sealed partial class PerformanceModel
{
    [RelayCommand(AllowConcurrentExecutions=true)] public Task MoveAsync(FrameRequest request)=>Safe(async()=>
    {
        if(!Here || Series is not {} s || !Ready || Shell.Busy || Connected)return;
        int Limit(int index)=>Math.Clamp(index,0,s.Count-1);
        int center=Limit(request.Anchor);
        FrameSpan Pan(int start,int length)
        {
            int first=Math.Clamp(start,0,s.Count-length);
            return new(first,first+length);
        }
        if(request.Gesture!=FrameGesture.Extend)selectionAnchor=null;
        switch(request.Gesture)
        {
            case FrameGesture.Focus:
            case FrameGesture.Step:
                at=request.Gesture==FrameGesture.Focus?center:Limit(at+(int)request.Amount);
                if(at>=Window.Start && at<Window.End)
                {
                    FrameInspector();
                    OnPropertyChanged(nameof(SelectedFrame));
                    OnPropertyChanged(nameof(CursorText));
                    return;
                }
                Window=Pan(at-Window.Count/2,Window.Count);
                break;
            case FrameGesture.Zoom:
                int count=Math.Clamp((int)Math.Round(Window.Count*request.Amount),Math.Min(4,s.Count),s.Count);
                double fraction=Math.Clamp((double)(center-Window.Start)/Window.Count,0,1);
                Window=Pan(center-(int)(count*fraction),count);
                break;
            case FrameGesture.Scroll:Window=Pan(Window.Start+(int)request.Amount,Window.Count);break;
            case FrameGesture.Extend:
            case FrameGesture.Select:
                // Keep the initial keyboard cursor (or the start of a drag) fixed even
                // when the moving endpoint crosses it or passes the viewport edge.
                if(request.Gesture==FrameGesture.Select)selectionAnchor=center;
                center=selectionAnchor??=at;
                at=Limit((request.Gesture==FrameGesture.Extend?at:0)+(int)request.Amount);
                Range=new(Math.Min(center,at),Math.Max(center,at)+1);
                if(at<Window.Start)Window=Pan(at,Window.Count);
                else if(at>=Window.End)Window=Pan(at-Window.Count+1,Window.Count);
                break;
            case FrameGesture.Reset:Window=Range=FrameSpan.All(s);break;
        }
        if(at<Window.Start || at>=Window.End)at=Window.Start+Window.Count/2;
        await ProjectAsync(VisibleToken);
    });

    [RelayCommand] Task FullAsync()=>MoveAsync(new(FrameGesture.Reset));
    [RelayCommand] Task FitAsync()=>Safe(async()=>
    {
        if(Series==null || Range.Count==0)return;
        Window=Range;at=Math.Clamp(at,Window.Start,Window.End-1);
        await ProjectAsync(VisibleToken);
    });
    [RelayCommand] Task NextPeakAsync()
    {
        if(Summary?.Peaks is not {Length:>0} peaks)return Task.CompletedTask;
        return MoveAsync(new(FrameGesture.Focus,peaks[(Array.IndexOf(peaks,at)+1)%peaks.Length]));
    }
    [RelayCommand] Task ChannelAsync(int key)=>Safe(async()=>
    {
        if(key<0 || key>=FrameGraph.Channels.Length || Series==null)return;
        int mask=options.Channels^(1<<key);
        if(mask==0)return;
        var token=VisibleToken;
        await Save(options with {Channels=mask},token);
        await ProjectAsync(token);
    });

    [RelayCommand] Task PinAsync()=>Safe(async()=>
    {
        if(Series is not {} s || Summary is not {} m)return;
        if(pinned==null)
        {
            pinned=m;Changed();Shell.Notify(T("Interval A saved. Drag another interval.","Intervalo A guardado. Arrastra otro intervalo."));
            return;
        }
        if(pinned.Span==Range){Shell.Notify(T("Select a different interval first.","Selecciona antes otro intervalo."));return;}
        var c=PerformanceComparison.Compare(s,pinned,s,m);
        Comparisons=[c,..Comparisons.Take(19)];
        pinned=null;tab=4;FindValue="";
        await Refilter(VisibleToken);Changed();
    });

    [RelayCommand] Task CompareAsync()=>Run(CompareLabel,async ct=>
    {
        if(Series is not {} current || Summary is not {} m)return;
        var choices=Captures.Where(c=>c.Id!=current.Capture.Id).ToArray();
        if(choices.Length==0){Shell.Notify(T("Import another session to compare.","Importa otra sesión para comparar."));return;}
        var labels=choices.Select(c=>c.Label).Append(T("Compare the eight most recent","Comparar las ocho más recientes")).ToArray();
        if(await Ui.Choose(CompareLabel,labels) is not int which)return;
        var comparisons=Comparisons.ToList();
        var progress=Shell.Progress();
        CaptureChoice[] list=which==choices.Length?choices.Take(8).ToArray():[choices[which]];
        for(int i=0;i<list.Length;i++)
        {
            progress.Report(new("compare",i,list.Length,list[i].Label));
            var series=await sessions.LoadAsync(list[i].Value!,ct);
            var b=Budget;
            var diff=await Task.Run(()=>PerformanceComparison.Compare(series,
                PerformanceStatistics.Measure(series,FrameSpan.All(series),b,ct),current,m),ct);
            if(!Here || current!=Series)return;
            comparisons.RemoveAll(c=>c.BaseId==diff.BaseId);
            comparisons.Insert(0,diff);
            if(diff.Regression && m.Span==FrameSpan.All(current))PublishFrameEvent(AutomationEvent.Regression,current.Capture,m);
        }
        Comparisons=comparisons.Take(20).ToArray();tab=4;
        await Refilter(ct);Changed();
    });

    void EditBudget()
    {
        var b=Budget;
        BudgetFields=[
            new("fps",T("Target FPS","FPS objetivo"),b.Target),
            new("miss",T("Allowed slow frames (%)","Fotogramas lentos tolerados (%)"),b.AllowedOver),
            new("cpu","CPU (ms)",b.CpuMs),new("gpu","GPU (ms)",b.GpuMs),
            new("mem",T("Used memory (MiB)","Memoria usada (MiB)"),b.MemoryMiB),
            new("alloc",T("GC per frame (B)","GC por fotograma (B)"),b.AllocationBytes),
            new("draw",E.FrameLabel(DrawCalls),b.DrawCalls),new("tris",E.FrameLabel(Triangles),b.Triangles),
            new("sessions",T("Saved sessions","Sesiones guardadas"),Retention.Sessions),
            new("size",T("Session data (MiB)","Datos de sesiones (MiB)"),Retention.MiB)];
    }
    [RelayCommand] void Rate(int value)
    {
        if(BudgetFields.Length>0)BudgetFields[0].Text=value.ToString();
    }
    [RelayCommand] Task ApplyAsync()=>Run(ApplyLabel,async ct=>
    {
        var fields=BudgetFields;
        if(fields.Length!=10)return;
        long? Count(int i)=>fields[i].Value==""?null:long.TryParse(fields[i].Value,out long v)?v:throw new EngineeringException("budget");
        var b=new FrameBudget(fields[0].Optional??0,fields[2].Optional,fields[3].Optional,fields[4].Optional,
            Count(5),Count(6),Count(7),fields[1].Optional??-1);
        var limits=new SessionLimits(fields[8].Number,fields[9].Number);
        b.Validate();limits.Validate();
        await Save(options with {Budget=b,Retention=limits},ct);
        Summary=null;Comparisons=[];pinned=null;
        if(Series!=null)await ProjectAsync(ct);
        Shell.Notify($"{L.Saved}  ·  {b.Milliseconds:0.###} ms");
    });

    [RelayCommand] Task PruneAsync()=>Run(PruneLabel,async ct=>
    {
        var id=ProjectId;
        var current=Series?.Capture.Id??0;
        var list=await Task.Run(()=>Hub.Store.AboveLimit(id,Retention,current,ct),ct);
        if(list.Length==0)
        {
            Shell.Notify(T("No other imports exceed the saved limits. The active session is protected.",
                "Ninguna otra importación supera los límites guardados. La sesión activa queda protegida."));return;
        }
        if(!await Ui.Confirm(PruneLabel,T("Remove these imported sessions from Atlas? This cannot be undone. Original files are kept. SQLite can reuse the space.",
            "¿Retirar estas sesiones importadas de Atlas? Es irreversible. Se conservan los originales. SQLite puede reutilizar el espacio.")+"  "+E.Size(list.Sum(x=>x.Bytes)),
            T("Remove imports","Retirar importaciones"),list.Select(x=>$"#{x.Id}   {E.Time(x.Utc)}   {E.Size(x.Bytes)}").ToArray()))return;
        if(!Here || id!=ProjectId || Series?.Capture.Id!=current)return;
        await Task.Run(()=>Hub.Store.RemoveSessions(id,list,ct),ct);
        Comparisons=[];
        await Reload(ct);Changed();
    });

    void FrameInspector()
    {
        if(Series is not {} f || Summary is not {} m)return;
        var d=f.Device;
        var frame=at;
        var fields=new List<DetailField>
        {
            new(E.FrameLabel(FrameUs),E.Counter(FrameUs,f[frame,FrameUs]),true),
            new("FPS",Number(1_000_000d/f[frame,FrameUs])),
            new(T("Budget","Objetivo"),Number(Budget.Milliseconds," ms")),
            new(T("Scene","Escena"),f.SceneAt(frame)),
            new(T("Selection","Selección"),RangeText),
            new(T("Mean","Media"),Number(m.MeanMs," ms")),
            new("P50 / P90",Number(m.P50)+" / "+Number(m.P90," ms")),
            new("P99 / P99.9",Number(m.P99)+" / "+Number(m.P999," ms")),
            new("σ",Number(m.StdDevMs," ms")),
            new("0.1% low",Number(m.Low01)),
            new("FPS ↓ / ↑",Number(m.MinimumFps)+" / "+Number(m.MaximumFps)),
            new(T("Growth","Crecimiento"),E.Delta(m.MemoryGrowth))
        };
        fields.AddRange(Enum.GetValues<FrameMetric>().Skip(2).Select(k=>new DetailField(E.FrameLabel(k),E.Counter(k,f[frame,k]))));
        fields.AddRange(new DetailField[] {
            new("CPU",d.Cpu),new("GPU",d.Gpu),new("RAM",E.Size(d.RamMiB*Units.MiB)),new("VRAM",E.Size(d.GpuMiB*Units.MiB)),
            new("OS",d.System),new("Unity",f.Capture.Header.Unity),new(T("Platform","Plataforma"),f.Capture.Header.Platform),
            new(T("Display","Pantalla"),$"{d.Width} × {d.Height}  ·  {Number(d.RefreshHz," Hz")}"),
            new("API",d.Api),new("Pipeline",d.Pipeline),new(T("Quality","Calidad"),d.Quality),
            new("VSync",d.Vsync?.ToString()??"—"),new(T("FPS limit","Límite FPS"),d.Target?.ToString()??"—")});
        Inspect(CursorText,E.Source(f.Capture.Header.Origin),"Performance",Title,fields,
            [Accuracy,T("Timing does not identify a responsible asset.","La coincidencia temporal no identifica un recurso responsable.")],
            [SceneLink(FrameVisit.At(f,frame)),..ContextLinks()]);
    }
    PageButton[] ContextLinks()=>[
        Link(L.MemoryTool,"Memory",()=>Shell.NavigateAsync(Area.Memory)),Link(L.BuildTool,"Builds",()=>Shell.NavigateAsync(Area.Builds)),
        Link(L.SmartTool,"Smart",()=>Shell.NavigateAsync(Area.Smart))];
}
