using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class MemoryModel
{
    SessionView? session,prior;
    SamplePoint[] visibleSamples=[];
    int section,counter,from,to;
    public SessionView? Recording=>session;
    public CaptureChoice[] SessionChoices {get;private set;}=[];
    public CaptureChoice[] PreviousChoices {get;private set;}=[];
    public Choice<int>[] Snapshots {get;private set;}=[];
    public string[] SessionModes {get;private set;}=[];
    public string[] Counters {get;private set;}=[];
    public PlotPoint[] Plot {get;private set;}=[];
    public int PlotIndex {get;private set;}=-1;
    public string Top {get;private set;}="";
    public string Bottom {get;private set;}="";
    public string PlotTitle=>Counters.Length>0?Counters[counter]+"   ·   "+L.MemChart:"";
    public bool HasSession=>Sessions && session!=null;
    public bool NoSession=>Sessions && session==null;
    public bool Timeline=>HasSession && section==0;
    public bool Comparing=>HasSession && section==4;
    public bool Between=>HasSession && section==3;
    public bool SnapshotMode=>HasSession && section is 2 or 3;
    public bool NeedComparison=>Comparing && prior==null;
    public bool NeedObjects=>SnapshotMode && Snapshots.Length<(Between?2:1);
    public bool HasComparison=>Comparing && prior!=null;
    public bool ShowPlot=>Timeline && Plot.Length>0;
    public string SessionSummary=>session is not {} s?"":E.Source(s.Capture.Header.Origin)+"   ·   "+s.Capture.Header.Platform+"   ·   "+
        s.Samples.Length+" "+L.MemSamples.ToLower(E.Culture)+"   ·   "+E.Duration(s.Samples[^1].ElapsedMs);
    public CaptureChoice? CurrentSession
    {
        get=>SessionChoices.FirstOrDefault(x=>x.Id==Hub.Session?.Id);
        set
        {
            if(Ready && Here && Shell.Idle && value?.Value is {} c && c.Id!=Hub.Session?.Id)
                _=SelectSessionAsync(c);
        }
    }
    public CaptureChoice? Earlier
    {
        get=>PreviousChoices.FirstOrDefault(x=>x.Id==prior?.Capture.Id);
        set
        {
            if(Ready && Here && Shell.Idle && value?.Value is {} c && c.Id!=prior?.Capture.Id)
                _=SelectEarlierAsync(c);
        }
    }
    public int SessionMode
    {
        get=>section;
        set {if(Ready && value is >=0 and <=4 && value!=section){section=value;FindValue="";Table.Reset();Schedule();}}
    }
    public int Counter
    {
        get=>counter;
        set {if(Ready && value is >=0 and <=4 && value!=counter){counter=value;Schedule();}}
    }
    public Choice<int>? From
    {
        get=>Snapshots.FirstOrDefault(c=>c.Value==from);
        set
        {
            if(!Ready || value==null || value.Value==from)return;
            from=value.Value;
            if(to<from)to=from;
            Schedule();
        }
    }
    public Choice<int>? To
    {
        get=>Snapshots.FirstOrDefault(c=>c.Value==to);
        set
        {
            if(!Ready || value==null || value.Value==to)return;
            to=value.Value;
            if(from>to)from=to;
            Schedule();
        }
    }

    void ClearSession()
    {
        session=prior=null;Plot=[];visibleSamples=[];Snapshots=[];SessionChoices=[];PreviousChoices=[];
        section=counter=from=to=0;PlotIndex=-1;
    }
    void InitSession()
    {
        SessionModes=[L.MemReadings,L.MemPeaks,L.MemObjects,L.MemBetween,L.EngDiff];
        Counters=[L.MemUsed,L.MemReserved,L.MemManaged,L.MemGpu,L.MemAlloc];
        SessionChoices=Choices(Hub.Sessions);
        PreviousChoices=SessionChoices.Where(x=>x.Id!=Hub.Session?.Id).ToArray();
    }
    async Task LoadSession(CancellationToken ct)
    {
        if(Hub.Session is not {} item){ClearSession();return;}
        var previous=PreviousChoices.FirstOrDefault(c=>c.Id==Prefs.CompareSessionId)?.Value??
            PreviousChoices.FirstOrDefault(c=>c.Value!.Header.Origin==item.Header.Origin)?.Value??PreviousChoices.FirstOrDefault()?.Value;
        var current=session?.Capture.Id==item.Id?session:await Hub.Captures.LoadAsync(item,ct);
        var old=previous==null?null:previous.Id==prior?.Capture.Id?prior:await Hub.Captures.LoadAsync(previous,ct);
        ct.ThrowIfCancellationRequested();
        var e=E;
        var choices=await Task.Run(()=>current.Samples.Where(x=>x.Inventory).Select(s=>
            new Choice<int>(s.Index,"#"+s.Index+"   ·   "+e.Duration(s.ElapsedMs)+"   ·   "+Name(s.Scene))).ToArray(),ct);
        ct.ThrowIfCancellationRequested();
        if(current!=session)
        {
            from=choices.FirstOrDefault()?.Value??0;
            to=choices.LastOrDefault()?.Value??0;
            counter=0;FindValue="";
        }
        session=current;prior=old;Snapshots=choices;
    }
    public Task SelectSessionAsync(Capture item)=>Run(L.MemObserve,ct=>ChooseSession(item,ct));
    async Task ChooseSession(Capture item,CancellationToken ct)
    {
        if(item.Project!=ProjectId || item.Header.Family!=EvidenceKind.Session)throw new EngineeringException("projectMismatch");
        long earlier=Hub.Session?.Id!=item.Id?Hub.Session?.Id??0:Prefs.CompareSessionId;
        await Hub.SaveAsync(Prefs with {SessionId=item.Id,CompareSessionId=earlier});
        InitSession();await LoadSession(ct);await Refilter(ct);
    }
    public Task SelectEarlierAsync(Capture item)=>Run(L.EngBaseline,async ct=>
    {
        if(!PreviousChoices.Any(p=>p.Id==item.Id))return;
        var data=await Hub.Captures.LoadAsync(item,ct);
        ct.ThrowIfCancellationRequested();
        await Hub.SaveAsync(Prefs with {CompareSessionId=item.Id});
        prior=data;
        await Refilter(ct);
    });

    sealed record CounterRow(string Title,CounterStats Values,CounterStats? Earlier=null);
    sealed record ObjectRow(ObjectObservation Value,string State,long? Delta);
    static long? SampleValue(SamplePoint p,int metric)=>metric switch
    {
        1=>p.ReservedBytes,2=>p.ManagedBytes,3=>p.GraphicsBytes,4=>p.GcFrameBytes,_=>p.UsedBytes
    };
    static long? Mean(CounterStats stats)=>stats.Average is {} a?(long)Math.Round(a):null;
    string Collections(long? n)=>n?.ToString("N0")??"—";
    static CounterStats[] AllStats(SessionView s)=>[s.Used,s.Reserved,s.Managed,s.Graphics,s.Allocations];

    async Task SessionRows(CancellationToken ct)
    {
        if(session is not {} s || NeedComparison || NeedObjects)
        {
            Table.Reset();InspectSession(null);return;
        }
        var key=Find.Trim();
        var e=E;
        var alerts=new List<string>();
        if(s.Capture.Header.Synthetic)alerts.Add(e.Message("synthetic"));
        if(s.Capture.Header.Origin=="Editor")alerts.Add(T("Editor activity is included.","Incluye la actividad del editor."));
        if(s.SustainedGrowth)alerts.Add(L.MemHighlight+" · "+e.RuleText(Rule.SessionGrowth).Cause);
        if(Timeline)
        {
            int metric=counter;
            var stats=AllStats(s)[metric];
            var display=await Task.Run(()=>
            {
                var rows=s.Samples.Where(p=>Matches(p.Scene,key) || Matches(p.Frame.ToString(),key) || Matches("#"+p.Index,key)).ToArray();
                ct.ThrowIfCancellationRequested();
                // Bound visual elements while preserving every exact value in the virtualized table.
                int stride=Math.Max(1,(rows.Length+1535)/1536);
                var series=rows.Chunk(stride).Select(g=>g.MaxBy(p=>SampleValue(p,metric)??-1)!).Select(p=>
                    new PlotPoint(e.Duration(p.ElapsedMs),SampleValue(p,metric),p,e.Duration(p.ElapsedMs)+"   ·   "+
                        e.Size(SampleValue(p,metric))+"   ·   "+p.Scene)).ToArray();
                return (rows,series,stride);
            },ct);
            ct.ThrowIfCancellationRequested();
            Plot=stats.Count==0?[]:display.series;
            Top=e.Size(Plot.Length>0?Plot.Max(x=>x.Bytes):null);
            Bottom=e.Size(Plot.Length>0?Plot.Min(x=>x.Bytes):null);
            visibleSamples=display.rows;
            PlotIndex=-1;
            Metrics=[new(L.MemMax,e.Size(stats.Peak),Counters[metric]),new(L.MemMean,e.Size(Mean(stats)),Counters[metric]),
                new(L.EngChange,e.Delta(stats.Delta)),new("GC · "+L.MemGc,Collections(s.Collections))];
            if(stats.Count==0)alerts.Add(T("The recorder did not provide this counter.","La captura no incluye este contador."));
            if(display.stride>1)alerts.Add(T("Chart shows peaks every ","El gráfico muestra máximos cada ")+display.stride+" "+L.MemSamples.ToLower(E.Culture));
            Table.Set(L,L.MemSamples,"Frame",metric==2?L.MemUsed:L.MemManaged,Counters[metric],visibleSamples,p=>
                new(p,e.Duration(p.ElapsedMs)+"   ·   "+Name(p.Scene),"#"+p.Index+(p.Inventory?"   ·   "+L.MemSnapshot:""),
                p.Frame.ToString("N0"),e.Size(metric==2?p.UsedBytes:p.ManagedBytes),e.Size(SampleValue(p,metric)),"Memory"));
        }
        else if(section==1)
        {
            var groups=await Task.Run(()=>s.Scenes.Where(x=>Matches(x.Key,key)).Select(x=>new CounterRow(x.Key,x.Value))
                .OrderByDescending(x=>x.Values.Peak).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            long peak=s.Used.Peak??0;
            Metrics=[new(L.MemUsed+" · "+L.MemMax,e.Size(s.Used.Peak)),new(L.MemMean,e.Size(Mean(s.Used))),
                new(L.EngScenes,s.Scenes.Count.ToString("N0")),new(L.MemSamples,s.Samples.Length.ToString("N0"))];
            Table.Set(L,L.EngScene,L.MemMean,L.EngChange,L.MemMax,groups,g=>new(g,Name(g.Title),L.MemSamples+"   "+g.Values.Count,
                e.Size(Mean(g.Values)),e.Delta(g.Values.Delta),e.Size(g.Values.Peak),"Scene",Ratio(g.Values.Peak??0,peak)));
        }
        else if(Comparing && prior is {} before)
        {
            var cmp=s.Compare(before);
            alerts.AddRange(cmp.Warnings.Select(e.Message));
            var stats=AllStats(s);var old=AllStats(before);
            var rows=Counters.Select((title,i)=>new CounterRow(title,stats[i],old[i])).Where(x=>Matches(x.Title,key)).ToArray();
            Metrics=[new(L.MemMax+" Δ",e.Delta(cmp.PeakDelta)),new(L.MemMean+" Δ",e.Delta(cmp.AverageDelta.HasValue?(long)Math.Round(cmp.AverageDelta.Value):null)),
                new(L.MemManaged+" Δ",e.Delta(cmp.ManagedPeakDelta)),new("GC Δ",Collections(cmp.CollectionsDelta))];
            Table.Set(L,L.MemObserved,L.EngBaseline,L.EngCapture,L.MemMax+" Δ",rows,c=>
                new(c,c.Title,L.MemMax,e.Size(c.Earlier?.Peak),e.Size(c.Values.Peak),e.Delta(c.Values.Peak-c.Earlier?.Peak),"Memory"));
        }
        else if(SnapshotMode)
        {
            var begin=from;var end=to;bool difference=Between;
            var details=await Task.Run(()=>
            {
                var changes=difference?s.Between(begin,end):null;
                IEnumerable<ObjectRow> items=changes==null?(s.Objects.GetValueOrDefault(end)??[]).Select(o=>new ObjectRow(o,"",null)):
                    changes.Loaded.Select(o=>new ObjectRow(o,e.T("Loaded","Cargado"),o.NativeBytes))
                    .Concat(changes.Unloaded.Select(o=>new ObjectRow(o,e.T("Unloaded","Descargado"),-o.NativeBytes)))
                    .Concat(changes.Changed.Select(x=>new ObjectRow(x.Object,e.Name(ChangeKind.Modified),x.Delta)));
                var rows=items.Where(x=>Matches(x.Value.Name,key) || Matches(x.Value.Type,key) || Matches(x.Value.Path,key) || Matches(x.State,key))
                    .OrderByDescending(o=>Math.Abs(o.Delta??o.Value.NativeBytes)).ToArray();
                ct.ThrowIfCancellationRequested();
                return (rows,changes);
            },ct);
            ct.ThrowIfCancellationRequested();
            if(details.changes is {} change)
                Metrics=[new(T("Loaded","Cargados"),change.Loaded.Length.ToString("N0")),new(T("Unloaded","Descargados"),change.Unloaded.Length.ToString("N0")),
                    new(L.EngChange,change.Changed.Length.ToString("N0")),new(L.MemUsed+" Δ",e.Delta(change.UsedChange))];
            else
            {
                var point=s.Samples[end];
                Metrics=[new(L.MemObjects,(s.Objects.GetValueOrDefault(end)?.Length??0).ToString("N0")),new(L.MemUsed,e.Size(point.UsedBytes)),
                    new(L.MemManaged,e.Size(point.ManagedBytes)),new(L.MemGpu,e.Size(point.GraphicsBytes))];
            }
            alerts.Add(L.MemSessionCaveat);
            Table.Set(L,L.MemObjects,difference?L.EngStatus:L.EngShared,L.MemNative,difference?L.EngChange:T("Retained","Retenida"),
                details.rows,o=>new(o,o.Value.Name.Length>0?o.Value.Name:o.Value.Id,o.Value.Type,
                    difference?o.State:e.Size(o.Value.SharedBytes),e.Size(o.Value.NativeBytes),
                    difference?e.Delta(o.Delta):e.Size(o.Value.RetainedBytes),"Memory"));
        }
        NoticeLine=string.Join("  ·  ",alerts.Distinct());
    }
    [RelayCommand] void TimePoint(PlotPoint? point)
    {
        if(point?.Data is not SamplePoint p)return;
        int index=Array.BinarySearch(visibleSamples,p,Comparer<SamplePoint>.Create((x,y)=>x.Index.CompareTo(y.Index)));
        if(index>=0)Table.Focus(index);
    }
}
