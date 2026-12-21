using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class BuildModel
{
    sealed record Branch(string Path,long Bytes,int Count);
    sealed record Used(string Path,int Degree,bool Common,bool Reported,long? Bytes,SceneUsage Scene);
    sealed record CatChange(BuildCategory Type,long Delta);
    object[] visible=[];
    public string MapHint {get;private set;}="";
    public string MapTitle=>T("Largest contributions","Mayores contribuciones");
    public string LegendTitle=>(ByGroup?L.EngGroup:L.EngCategory)+"   ·   "+L.EngShare;
    public string SceneTitle=>L.EngSceneSize;
    public Choice<BuildMetric>[] ComparisonMetrics {get;private set;}=[];
    public Choice<BuildMetric>? ComparisonMeasure
    {
        get=>ComparisonMetrics.FirstOrDefault(x=>x.Value==metric);
        set=>Measure=value;
    }
    public bool DiffStats=>CompareReady && comparisons.Length>0;
    public bool ShowDiffBars=>DiffStats && DeltaBars.Length>0;
    public MeterRow[] DeltaBars {get;private set;}=[];
    public string DeltaHeading=>T("Largest changes by category","Mayores cambios por categoría");
    public bool Highlight=>!Budgets && (HasWarning || (!Overview && HasNotice));
    public bool MainArea=>HasView && !Budgets;
    public bool UseComparison=>Compare || History;
    public bool ShowMetric=>Overview || Compare;
    public bool HasDerivedChart=>HasMap || ShowDist;
    public bool NeedDemo=>Demo && !HasView;
    public bool ShowSelectors=>HasView && !History && !HasMultiple;
    public bool ShowDetailFilter=>Overview || ShowScenes || CompareReady;
    public bool ShowsComparison=>CompareReady && !HasMultiple;
    public bool HasBase=>Baselines.Length>0;
    public bool NoOverviewRows=>Overview && Table.Empty;
    public bool ShowDist=>Overview && display==0 && Distribution.Length>0;

    protected override async Task Refilter(CancellationToken ct)
    {
        var data=view;
        var e=E;
        var key=Find.Trim();
        NoticeText="";
        Metrics=[];
        if(Budgets){BudgetInspector();Changed();return;}
        if(data==null){Empty();Changed();return;}
        if(Overview)
        {
            var chosen=category;var partition=group;var current=metric;var directory=folder;int mode=display;
            var source=data.Items(current);
            var result=await Task.Run(()=>
            {
                var groups=data.Distribution(current);
                var groupValues=groups.Select(g=>new Choice<BuildCategory?>(g.Category,e.Name(g.Category))).ToArray();
                long total=groups.Sum(x=>x.Bytes);
                string prefix=directory.Length==0?"":directory+"/";
                var selected=new List<Contribution>();
                foreach(var item in source)
                {
                    ct.ThrowIfCancellationRequested();
                    if((partition==null || partition.Group==item.Group && partition.Location==item.Location) &&
                        (chosen==null || chosen==item.Category) && (mode!=2 || item.Path.StartsWith(prefix,StringComparison.Ordinal)) &&
                        (Matches(item.Path,key) || Matches(item.Guid,key) || Matches(item.Group,key) || Matches(item.Role,key)))selected.Add(item);
                }
                var ordered=selected.OrderByDescending(x=>x.Bytes).ThenBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).ToArray();
                object[] rows=ordered;
                if(mode==2)
                {
                    var folders=new Dictionary<string,(long Bytes,int N)>();
                    var here=new List<object>();
                    foreach(var item in ordered)
                    {
                        ct.ThrowIfCancellationRequested();
                        int slash=item.Path.IndexOf('/',prefix.Length);
                        if(slash<0)here.Add(item);
                        else
                        {
                            var path=item.Path[..slash];
                            var prior=folders.GetValueOrDefault(path);
                            folders[path]=(checked(prior.Bytes+item.Bytes),prior.N+1);
                        }
                    }
                    var dirs=folders.Select(x=>new Branch(x.Key,x.Value.Bytes,x.Value.N)).OrderByDescending(x=>x.Bytes);
                    rows=dirs.Cast<object>().Concat(here).ToArray();
                }
                var displayMap=mode!=0?[]:ordered.Take(14).Where(x=>x.Bytes>0).ToArray();
                long countBytes=displayMap.Sum(x=>x.Bytes);
                var chart=displayMap.Select((x,i)=>new ChartRow(Name(x.Path),x.Bytes,1,total,new(),i,x.Key)).ToArray();
                string Label(BundleGroup k)=>string.IsNullOrEmpty(k.Group)?e.Name(k.Location):k.Group+"  ·  "+e.Name(k.Location);
                var partitions=current==BuildMetric.Bundles?data.Layout.Groups:[];
                var options=partitions.Select(p=>new Choice<BundleGroup?>(p.Key,Label(p.Key))).ToArray();
                var categories=current==BuildMetric.Bundles?partitions.Take(24).Select(p=>
                    new MeterRow(Label(p.Key),e.Percent(p.Share),p.Share,p.Key,
                        Hint:Label(p.Key)+"  ·  "+e.Size(p.Bytes)+"  ·  "+p.Count.ToString("N0"))).ToArray():
                    groups.Select(x=>new MeterRow(e.Name(x.Category),e.Percent(x.Share),x.Share,
                    x.Category,Hint:e.Size(x.Bytes)+" · "+x.Count.ToString("N0"))).ToArray();
                long packed=current==BuildMetric.Packed?total:data.Packed.Sum(x=>x.Bytes);
                return (rows,chart,categories,total,countBytes,groupValues,packed,options);
            },ct);
            ct.ThrowIfCancellationRequested();
            visible=result.rows;
            Map=result.chart;Distribution=result.categories;
            Categories=[new(null,L.AllKinds),..result.groupValues];
            Groups=[new(null,T("All groups","Todos los grupos")),..result.options];
            MapHint=Map.Length+"   ·   "+e.Size(result.countBytes);
            var h=data.Header;
            Metrics=current==BuildMetric.Bundles?
                [new(T("Known local","Local conocido"),e.Size(data.Layout.KnownLocalBytes)),new(T("Remote","Remoto"),e.Size(data.Layout.KnownRemoteBytes)),
                 new(T("Unknown","Desconocido"),e.Size(data.Layout.UnclassifiedBytes)),new(L.EngShared,data.Layout.SharedMembers.Count.ToString("N0"))]:
                [new(L.EngOutput,e.Size(h.OutputBytes),L.EngOutput),
                 new(L.EngPacked,data.Packed.Length==0?"—":e.Size(result.packed),L.EngPacked),
                 new(L.Files,data.Files.Length==0?"—":data.Files.Length.ToString("N0")),new(L.EngTime,e.Duration(h.DurationMs))];
            Table.Set(L,L.EngContributors,current==BuildMetric.Bundles?L.EngGroup:L.EngCategory,L.EngShare,L.EngSize,visible,x=>
            {
                if(x is Branch b)return new(x,Name(b.Path),b.Count+" "+L.Files,L.Folder,e.Percent(result.total>0?b.Bytes*100d/result.total:0),
                    e.Size(b.Bytes),"Folder",Ratio(b.Bytes,result.total),group:true);
                var c=(Contribution)x;
                var extra=current==BuildMetric.Bundles?e.Name(c.Location):Parent(c.Path);
                return new(x,Name(c.Path),extra,current==BuildMetric.Bundles?c.Group:e.Name(c.Category),
                    e.Percent(result.total>0?c.Bytes*100d/result.total:0),e.Size(c.Bytes),current==BuildMetric.Bundles?"Builds":FileIcon(c.Path),Ratio(c.Bytes,result.total));
            });
        }
        if(Scenes)
        {
            var current=data.Scenes.FirstOrDefault(s=>s.Scene==scene);
            if(current==null){InspectData(data);Changed();return;}
            var processed=await Task.Run(()=>
            {
                var sizes=data.Packed.GroupBy(x=>x.Path).ToDictionary(g=>g.Key,g=>g.Sum(x=>x.Bytes));
                var others=new HashSet<string>();
                foreach(var other in data.Scenes)
                {
                    ct.ThrowIfCancellationRequested();
                    if(other==current)continue;
                    others.Add(other.Scene);others.UnionWith(other.Parents.Keys);others.UnionWith(other.Untraced);
                }
                var confirmed=current.Reported.ToHashSet();
                var uses=current.Parents.Keys.Concat(current.Untraced).Where(p=>Matches(p,key)).Select(p=>
                    new Used(p,!current.Parents.TryGetValue(p,out var parent)?0:parent==current.Scene?1:2,
                        others.Contains(p),confirmed.Contains(p),sizes.TryGetValue(p,out var b)?b:null,current))
                    .OrderByDescending(x=>x.Bytes).ThenBy(x=>x.Path).ToArray();
                long max=data.Scenes.Max(s=>s.ExclusiveBytes)??0;
                var plot=data.Scenes.OrderByDescending(s=>s.ExclusiveBytes).Where(s=>s.ExclusiveBytes!=null)
                    .Select(s=>new MeterRow(Name(s.Scene),e.Size(s.ExclusiveBytes),Ratio(s.ExclusiveBytes!.Value,max),s.Scene,Hint:s.Scene)).ToArray();
                return (uses,plot);
            },ct);
            ct.ThrowIfCancellationRequested();
            visible=processed.uses;
            SceneBars=processed.plot;
            Metrics=[new(L.EngExclusive,e.Size(current.ExclusiveBytes)),new(L.EngInclusive,e.Size(current.InclusiveBytes)),
                new(L.EngShared,current.Shared.ToString("N0")),new(T("No size","Sin tamaño"),current.Unattributed.ToString("N0"))];
            NoticeText=T("Known packed bytes only. Inclusive totals overlap between scenes.",
                "Solo bytes empaquetados conocidos. Los acumulados de distintas escenas se solapan.");
            Table.Set(L,L.EngAsset,L.EngLinks,T("Usage","Uso"),L.EngPacked,processed.uses,u=>
                new(u,Name(u.Path),Parent(u.Path),u.Degree==1?L.EngDirect:u.Degree==2?L.EngIndirect:T("Untraced","Sin traza"),
                    u.Common?L.EngShared:L.EngExclusive,E.Size(u.Bytes),FileIcon(u.Path)));
        }
        if(History)
        {
            var records=Hub.BuildHistory.Where(c=>Matches(c.Header.Label,key) || Matches(c.Header.Platform,key)).ToArray();
            visible=records;
            Plot=records.Where(c=>c.Header.OutputBytes!=null).Reverse().Select(c=>new PlotPoint(c.Header.Label,c.Header.OutputBytes,c,CaptureChoice.Of(c,L).Label)).ToArray();
            Table.Set(L,L.EngHistory,L.EngTime,L.EngScope,L.EngOutput,records,c=>
                new(c,c.Header.Label,c.Header.Platform+" · "+L.Date(c.Header.Utc),E.Duration(c.Header.DurationMs),
                    c.Id==baseline?L.EngBaseline:E.Source(c.Header.Origin),E.Size(c.Header.OutputBytes),"Builds",
                    selected:marked.Contains(c.Id),mark:c.Id==baseline?null:MarkBuild),
                    Array.FindIndex(records,c=>c.Id==view?.Capture.Id));
        }
        if(Compare)await ShowComparisons(data,key,ct);
        Changed();
    }

    void MarkBuild(EvidenceRow row,bool value)
    {
        var id=((Capture)row.Data).Id;
        if(value)marked.Add(id);else marked.Remove(id);
        comparisons=[];changeIndex=0;
        OnPropertyChanged(nameof(CanCompareMarked));OnPropertyChanged(nameof(HistoryHeading));
    }
    async Task ShowComparisons(BuildView data,string filter,CancellationToken ct)
    {
        if(Base?.Value is not {} from){InspectData(data);return;}
        if(comparisons.Length==0 || previous?.Capture.Id!=baseline)
        {
            var choice=metric;
            var targets=marked.Count>0?Hub.BuildHistory.Where(c=>marked.Contains(c.Id) && c.Id!=from.Id).OrderBy(c=>c.Header.Utc).ToArray():[data.Capture];
            var earlier=previous?.Capture.Id==from.Id?previous:await Hub.BuildViews.LoadAsync(from,ct);
            List<BuildDelta> rows=[];
            foreach(var item in targets)
            {
                ct.ThrowIfCancellationRequested();
                var other=data.Capture.Id==item.Id?data:await Hub.BuildViews.LoadAsync(item,ct);
                rows.Add(await Task.Run(()=>BuildComparison.Compare(earlier,other,choice,ct),ct));
            }
            ct.ThrowIfCancellationRequested();
            comparisons=[..rows];previous=earlier;
            ComparisonMetrics=Enum.GetValues<BuildMetric>().Where(m=>m==choice || earlier.Items(m).Length>0)
                .Select(m=>new Choice<BuildMetric>(m,E.Name(m))).ToArray();
            SelectedComparisons=comparisons.Select(d=>CaptureChoice.Of(d.To,L).Label).ToArray();
        }
        if(comparisons.Length==0)return;
        changeIndex=Math.Min(changeIndex,comparisons.Length-1);
        var d=comparisons[changeIndex];
        long max=d.Categories.Values.Select(v=>Math.Abs(v)).DefaultIfEmpty().Max();
        DeltaBars=d.Categories.Where(x=>x.Value!=0).OrderByDescending(x=>Math.Abs(x.Value))
            .Select(x=>new MeterRow(E.Name(x.Key),E.Delta(x.Value),Ratio(Math.Abs(x.Value),max),x.Key,Hint:E.Name(x.Key))).ToArray();
        NoticeText=E.Choices(d.Warnings);
        if(d.Settings.Length>0)NoticeText+="  ·  "+T("Changed","Cambios")+"   "+string.Join(", ",d.Settings.Select(E.Message));
        if(NoticeText.Length==0)NoticeText=HasMultiple?DeltaHeading+"  ·  "+E.Name(d.Metric):L.EngHistoryChoices;
        Metrics=[new(L.EngGrowth,E.Delta(d.OutputDelta)),new(L.EngChange,E.Percent(d.Percent)),
            new(L.EngTime+" Δ",E.Duration(d.DurationDelta)),new(L.EngChanges,d.Changes.Length.ToString("N0"))];
        if(compareMode==0)
        {
            var group=deltaCategory;
            var changes=await Task.Run(()=>d.Changes.Where(x=>(!group.HasValue || x.After?.Category==group || x.Before?.Category==group) &&
                Matches(x.Path,filter)).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            visible=changes;
            Table.Set(L,group.HasValue?E.Name(group.Value):L.EngChanges,T("Before","Antes"),T("After","Después"),"Δ  ·  "+E.Name(d.Metric),changes,x=>
                new(x,Name(x.Path),E.Name(x.Kind)+"  ·  "+Parent(x.Path),E.Size(x.Before?.Bytes),E.Size(x.After?.Bytes),E.Delta(x.Delta),FileIcon(x.Path)));
        }
        else if(compareMode==1)
        {
            var kinds=d.Categories.Where(x=>Matches(E.Name(x.Key),filter)).Select(x=>new CatChange(x.Key,x.Value))
                .OrderByDescending(x=>Math.Abs(x.Delta)).ToArray();
            visible=kinds;
            Table.Set(L,L.EngCategory,"","",L.EngChange,kinds,x=>
                new(x,E.Name(x.Type),"","","",E.Delta(x.Delta),"Storage",Ratio(Math.Abs(x.Delta),max)));
        }
        else
        {
            var changes=await Task.Run(()=>d.Links.Where(x=>Matches(x.Path,filter)||Matches(x.Target,filter)).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            visible=changes;
            Table.Set(L,L.EngLinks,T("From","Desde"),"",L.EngChange,changes,x=>
                new(x,Name(x.Target),x.Path,Name(x.Path),"",E.Name(x.Added?ChangeKind.Added:ChangeKind.Removed),"Dependencies"));
        }
    }
    [RelayCommand] public void DeltaBar(MeterRow? row)
    {
        if(row?.Data is not BuildCategory k)return;
        if(comparisons.Length==0)return;
        compareMode=0;FindValue="";
        deltaCategory=deltaCategory==k?null:k;
        Schedule();
    }
}
