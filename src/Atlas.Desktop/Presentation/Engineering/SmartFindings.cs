using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SmartModel
{
    sealed record AdviceGroup(string Category,Advice[] Items);
    sealed record Hidden(bool File,string Key,string Display,string Path);
    readonly HashSet<string> picked=[];
    Advice[] visible=[];
    int order,risk,gain,execution;
    bool grouped=true;
    public string[] Orders {get;private set;}=[];
    public string[] Risks {get;private set;}=[];
    public string[] Gains {get;private set;}=[];
    public string[] Methods {get;private set;}=[];
    public string PreviewLabel=>L.SmartPreview+"   ·   "+picked.Count.ToString("N0");
    public string MarkLabel=>L.SmartMark+"   ("+visible.Length.ToString("N0")+")";
    public bool CanPlan=>picked.Count>0;
    public bool CanMark=>visible.Length>0;
    public int Picked=>picked.Count;
    public int Order {get=>order;set=>Filter(ref order,value,Orders);}
    public int RiskFilter {get=>risk;set=>Filter(ref risk,value,Risks);}
    public int Gain {get=>gain;set=>Filter(ref gain,value,Gains);}
    public int Method {get=>execution;set=>Filter(ref execution,value,Methods);}
    public bool Grouped
    {
        get=>grouped;
        set {if(Ready && SetProperty(ref grouped,value))Schedule();}
    }
    void Filter(ref int field,int value,string[] options)
    {
        if(!Ready || field==value || value<0 || value>=options.Length)return;
        field=value;Schedule();
    }
    void InitFilters()
    {
        Orders=Enum.GetValues<OrderMetric>().Select(m=>E.Name(m)).ToArray();
        Risks=[L.SmartRisks,..Enum.GetValues<Risk>().Select(r=>E.Name(r))];
        Gains=[L.SmartBenefits,..Enumerable.Range(1,5).Select(i=>E.Name((OrderMetric)i)),L.SmartNoEstimate];
        Methods=[L.SmartExecution,..Enum.GetValues<Execution>().Select(m=>E.Name(m))];
    }
    void ClearFiltersCore(){FindValue="";order=risk=gain=execution=0;}
    [RelayCommand] void ClearFilters(){ClearFiltersCore();Schedule();}
    static bool Benefit(Advice a,int value)=>value switch
    {
        0=>true,6=>a.Savings==new Savings(),_=>a.Savings.For((OrderMetric)value)>0
    };
    static string Value(Advice a,OrderMetric m,EngineeringLanguage e)=>m switch
    {
        OrderMetric.Risk=>e.Name(a.Risk),OrderMetric.Cost=>e.Name(a.Cost),OrderMetric.Quality=>e.Name(a.Quality),
        OrderMetric.Confidence=>e.Name(a.Confidence),OrderMetric.Category=>e.Category(a.Category),
        OrderMetric.Source or OrderMetric.Local or OrderMetric.Build or OrderMetric.Gpu or OrderMetric.Cpu=>e.Size(a.Savings.For(m)),
        _=>a.Priority.ToString("0.##",e.Culture)
    };
    static string MainFile(Advice a,EngineeringLanguage e)=>a.Frame is {} frame?
        "#"+frame.Visit.Number+"  ·  "+e.FrameFacts(frame):a.Files.Length==0?e.Category(a.Category):a.Path+
        (a.Files.Length>1?"   +"+(a.Files.Length-1).ToString("N0"):"");
    async Task FindingsRows(AnalysisBatch data,CancellationToken ct)
    {
        string key=Find.Trim();
        int filterRisk=risk,benefit=gain,method=execution;
        bool group=grouped;
        var e=E;
        var mode=(OrderMetric)order;
        var field=benefit is >=1 and <=5 && mode==OrderMetric.Priority?(OrderMetric)benefit:mode==OrderMetric.Path?OrderMetric.Priority:mode;
        var results=await Task.Run(()=>
        {
            var names=Enum.GetValues<Rule>().ToDictionary(r=>r,r=>e.Name(r));
            var allowed=data.Items.Where(a=>
            {
                ct.ThrowIfCancellationRequested();
                return (filterRisk==0 || (int)a.Risk==filterRisk-1) && Benefit(a,benefit) &&
                    (method==0 || (int)a.Execution==method-1) && (Matches(names[a.Rule],key) || Matches(a.Evidence,key) ||
                    a.Frame is {} signal && (Matches(e.FindingTitle(a),key) || Matches(e.FrameLabel(signal.Finding.Metric),key) ||
                        Matches(signal.Visit.Scene,key)) || Matches(a.Id,key) || Matches(e.Category(a.Category),key) || a.Files.Any(x=>Matches(x,key)));
            });
            var items=(mode==OrderMetric.Priority?allowed:Ranking.Sort(allowed,mode)).ToArray();
            object[] display=items;
            if(group)
            {
                List<object> rows=[];
                foreach(var g in items.GroupBy(a=>a.Category))
                {
                    ct.ThrowIfCancellationRequested();
                    var category=g.ToArray();
                    rows.Add(new AdviceGroup(g.Key,category));rows.AddRange(category);
                }
                display=rows.ToArray();
            }
            return (items,display,applicable:data.Items.Count(a=>a.Applicable),high:data.Items.Count(a=>a.Risk==Risk.High),
                manual:data.Items.Count(a=>a.Execution==Execution.Manual));
        },ct);
        ct.ThrowIfCancellationRequested();
        visible=results.items;
        Metrics=[new(L.SmartAdvice,data.Items.Length.ToString("N0")),new(L.SmartActionable,results.applicable.ToString("N0")),
            new(E.Name(Execution.Manual),results.manual.ToString("N0")),new(T("High risk","Riesgo alto"),results.high.ToString("N0"))];
        var notes=new List<string>();
        if(data.Sources?.Models is {} survey && (survey.Limited || survey.Rows.Length>survey.Measured))
            notes.Add(E.SourceCoverage(survey)+"  ·  "+L.IntelligenceTitle+" → 3D");
        if(data.Synthetic)notes.Add(E.Message("syntheticPlan"));
        if(data.Git.State is "untrusted" or "conflict")notes.Add(E.Message("gitReview"));
        if(data.Memory.Unavailable+data.Memory.Stale>0)notes.Add(T("Review missing or stale inputs in Memory Analyzer.","Revisa los datos ausentes u obsoletos en Memoria."));
        if(Active?.Info.Complete==false)notes.Add(E.Message("projectMismatch"));
        Message=string.Join("  ·  ",notes);
        Table.Set(L,L.SmartAdvice,L.SmartRisk,L.SmartAction,E.Name(field),results.display,x=>
        {
            if(x is AdviceGroup g)return new(g,e.Category(g.Category),"","","",g.Items.Length.ToString("N0"),"Folder",group:true);
            var a=(Advice)x;
            return new(a,e.FindingTitle(a),MainFile(a,e),e.Name(a.Risk),e.Name(a.Execution),Value(a,field,e),
                a.Frame!=null?"Performance":a.Files.Length==0?"Info":FileIcon(a.Path),selected:picked.Contains(a.Id),mark:MarkAdvice);
        },group && visible.Length>0?1:0,L.NoFindings,visible.Length);
    }
    void MarkAdvice(EvidenceRow row,bool selected)
    {
        if(row.Data is not Advice item || !Findings)return;
        if(selected)picked.Add(item.Id);else picked.Remove(item.Id);
        MarkChanged();
    }
    void MarkChanged()
    {
        plan=null;inPlan=[];stepRows=[];Projection=[];
        OnPropertyChanged(nameof(PreviewLabel));OnPropertyChanged(nameof(CanPlan));OnPropertyChanged(nameof(Picked));
    }
    void MarkBatch(Advice[] items)
    {
        foreach(var a in items)picked.Add(a.Id);
        RefreshMarks();
    }
    void RefreshMarks()
    {
        foreach(var row in Table.Rows)
            if(row.Data is Advice a)row.ShowPick(picked.Contains(a.Id));
        MarkChanged();
    }
    [RelayCommand] public void MarkAll(){if(Findings)MarkBatch(visible);}
    [RelayCommand] public void ClearSelection(){if(Findings){picked.Clear();RefreshMarks();}}
    void InspectGroup(AdviceGroup group)
    {
        Inspect(E.Category(group.Category),"","Folder",L.SmartAdvice,[new(L.SmartAdvice,group.Items.Length.ToString("N0"))],
            [L.SmartImmediate],[Link(T("Select group","Marcar grupo"),"Check",()=>{MarkBatch(group.Items);return Task.CompletedTask;},true)]);
    }

    public Task IgnoreAsync(Advice advice,bool file)=>Run(file?L.SmartExclude:L.SmartIgnore,async ct=>
    {
        if(batch is not {} data || !Findings || !data.Items.Contains(advice))return;
        string key=advice.Path;
        if(file)
        {
            if(advice.OutputPath || advice.Files.Length==0)return;
            if(advice.Files.Length>1)
            {
                if(await Ui.Choose(L.SmartExclude,advice.Files) is not int i)return;
                key=advice.Files[i];
            }
            await Hub.SaveAsync(Prefs with {Excluded=[..Prefs.Excluded,key]});
        }
        else
        {
            var labels=new Dictionary<string,IgnoredAdvice>(Prefs.IgnoredLabels){[advice.Id]=new(advice.Rule,key)};
            await Hub.SaveAsync(Prefs with {Ignored=[..Prefs.Ignored,advice.Id],IgnoredLabels=labels});
        }
        var keep=await Task.Run(()=>data.Items.Where(a=>file?a.OutputPath || !a.Files.Contains(key,RelativePath.Comparer):a.Id!=advice.Id).ToArray());
        batch=data with {Items=keep};
        picked.IntersectWith(keep.Select(x=>x.Id));MarkChanged();
        await Refilter(ct);
    });

    async Task HiddenRows(CancellationToken ct)
    {
        string key=Find.Trim();var settings=Prefs;var e=E;
        var rows=await Task.Run(()=>
        {
            var files=settings.Excluded.Select(x=>new Hidden(true,x,Name(x),x));
            var findings=settings.Ignored.Select(id=>settings.IgnoredLabels.TryGetValue(id,out var value)?
                new Hidden(false,id,e.Name(value.Rule),value.Path):new Hidden(false,id,id,""));
            return files.Concat(findings).Where(x=>Matches(x.Path,key) || Matches(x.Display,key)||Matches(x.Key,key)).ToArray();
        },ct);
        ct.ThrowIfCancellationRequested();
        Message=L.SmartExcludeHint;
        Table.Set(L,L.SmartHidden,"","",L.EngCategory,rows,h=>new(h,h.Display,h.Path,"","",h.File?L.EngAsset:L.Finding,
            h.File?"File":"Smart"),emptyLabel:L.SmartNoExcluded);
    }
    void InspectHidden(Hidden item)
    {
        Inspect(item.Display,item.Path,item.File?"File":"Smart",L.SmartHidden,[new(item.File?L.Path:"ID",item.Key)],
            [L.SmartExcludeHint],[Link(L.SmartInclude,"Refresh",()=>IncludeAsync(item.Key,item.File),true)]);
    }
    public Task IncludeAsync(string key,bool file)=>Run(L.SmartInclude,async ct=>
    {
        var labels=new Dictionary<string,IgnoredAdvice>(Prefs.IgnoredLabels);
        labels.Remove(key);
        await Hub.SaveAsync(file?Prefs with {Excluded=Prefs.Excluded.Where(x=>x!=key).ToArray()}:
            Prefs with {Ignored=Prefs.Ignored.Where(x=>x!=key).ToArray(),IgnoredLabels=labels});
        ClearBatch();
        await Refilter(ct);
    });
}
