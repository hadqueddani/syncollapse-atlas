using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class MemoryModel
{
    int sort,chart;
    ResourceType? type;
    MemoryEstimate[] rows=[];
    readonly Dictionary<string,MemoryEstimate> selected=[];
    public MeterRow[] Distribution {get;private set;}=[];
    public Choice<ResourceType?>[] Types {get;private set;}=[];
    public string[] Order {get;private set;}=[];
    public string[] Charts {get;private set;}=[];
    public int Count=>selected.Count;
    public bool Picked=>Count>0;
    public string SelectionLabel=>L.MemSimulation+"  ·  "+Count.ToString("N0");
    public string DistributionLabel=>L.MemSplit+"  ·  "+(result==null?"":E.Size(chart==0?result.Totals.Gpu:result.Totals.Cpu));
    public bool HasDistribution=>HasResult && Distribution.Length>0;
    public bool OverBudget=>result?.BudgetAlerts().Any()==true;
    public string BudgetLabel=>T("Over budget","Exceso")+" · "+string.Join(" + ",result?.BudgetAlerts().Select(x=>x=="ramBudget"?"RAM":"GPU")??[]);
    public string ProfileStatus=>result==null?"":string.Join("  ·  ",result.BudgetAlerts().Select(E.Message));
    public int Sort
    {
        get=>sort;
        set {if(Ready && value>=0 && value<Order.Length && sort!=value){sort=value;Schedule();}}
    }
    public int Chart
    {
        get=>chart;
        set {if(Ready && value>=0 && value<Charts.Length && chart!=value){chart=value;Schedule();}}
    }
    public Choice<ResourceType?>? Kind
    {
        get=>Types.FirstOrDefault(x=>x.Value==type);
        set {if(Ready && value!=null && value.Value!=type){type=value.Value;Schedule();}}
    }
    void InitSort()
    {
        Order=["GPU ↓","RAM ↓",L.MemSourceSize+" ↓",L.EngPacked+" ↓",L.MemConfidence+" ↑",T("Name","Nombre")+" ↑"];
        Charts=["GPU","RAM"];
        Types=[new(null,L.AllKinds),..Enum.GetValues<ResourceType>().Select(t=>new Choice<ResourceType?>(t,E.Name(t)))];
    }
    static bool Applicable(MemoryEstimate m)=>m.Resource.Type is ResourceType.Texture or ResourceType.Audio or ResourceType.Mesh;
    async Task EstimateRows(MemoryResult data,CancellationToken ct)
    {
        var key=Find.Trim();
        var category=type;int order=sort,index=chart;
        var e=E;
        var total=data.Totals;
        var display=await Task.Run(()=>
        {
            var wanted=data.Items.Where(x=>
            {
                ct.ThrowIfCancellationRequested();
                var r=x.Resource;
                return (category==null || r.Type==category) &&
                    (Matches(r.Path,key) || Matches(r.Guid,key) || Matches(r.Importer,key) || Matches(r.ActualFormat,key) ||
                     Matches(r.Texture?.Format??"",key) || Matches(r.ObjectId,key));
            });
            var sorted=order switch
            {
                1=>wanted.OrderByDescending(x=>x.Cpu),
                2=>wanted.OrderByDescending(x=>x.Resource.SourceBytes),
                3=>wanted.OrderByDescending(x=>x.Packed),
                4=>wanted.OrderBy(x=>x.Confidence),
                5=>wanted.OrderBy(x=>x.Resource.Path,StringComparer.OrdinalIgnoreCase),
                _=>wanted.OrderByDescending(x=>x.Gpu)
            };
            var items=sorted.ThenBy(x=>x.Resource.Path,StringComparer.OrdinalIgnoreCase).ToArray();
            ct.ThrowIfCancellationRequested();
            long known=(index==0?total.Gpu:total.Cpu)??0;
            var byType=data.Items.GroupBy(m=>m.Resource.Type)
                .Select(group=>(type:group.Key,values:group.Select(x=>index==0?x.Gpu:x.Cpu).OfType<long>().ToArray()))
                .Where(g=>g.values.Length>0).Select(g=>(g.type,size:g.values.Sum(),n:g.values.Length))
                .OrderByDescending(x=>x.size).Select(g=>new MeterRow(e.Name(g.type),e.Size(g.size),Ratio(g.size,known),g.type,
                    Hint:e.Name(g.type)+"  ·  "+g.n+"  ·  "+e.Percent(known==0?null:Ratio(g.size,known)))).ToArray();
            return (items,byType);
        },ct);
        ct.ThrowIfCancellationRequested();
        rows=display.items;
        Distribution=display.byType;
        Metrics=[new("RAM · "+total.CpuKnown.ToString("N0")+"/"+total.Count.ToString("N0"),e.Size(total.Cpu),L.MemCount),
            new("GPU · "+total.GpuKnown.ToString("N0")+"/"+total.Count.ToString("N0"),e.Size(total.Gpu),L.MemCount),
            new(L.MemSourceSize,e.Size(total.Source),L.MemFileHint),new(L.EngPacked,e.Size(total.Packed),data.Build?.Header.Label??L.EngNoMeasure)];
        List<string> line=[data.Platform.Unified?e.Message("unified"):L.MemSeparate];
        if(data.Stale>0)line.Add(T("Stale entries","Entradas obsoletas")+"  "+data.Stale);
        if(data.Unavailable>0)line.Add(T("Missing data","Sin datos")+"  "+data.Unavailable);
        if(data.Inventory?.Header.Synthetic==true || data.Build?.Header.Synthetic==true)line.Add(e.Message("synthetic"));
        NoticeLine=string.Join("   ·   ",line);
        var column=sort switch{2=>L.MemSourceSize,3=>L.EngPacked,_=>L.MemConfidence};
        Table.Set(L,L.MemObjects,column,"RAM","GPU",rows,m=>
        {
            var r=m.Resource;
            string detail=e.Name(r.Type)+"   ·   "+(r.Texture?.Format??r.Audio?.Codec??(r.Mesh is {} mesh?mesh.Vertices.ToString("N0")+e.T(" vertices"," vértices"):Parent(r.Path)));
            return new(m,Name(r.Path),detail,order switch{2=>e.Size(r.SourceBytes),3=>e.Size(m.Packed),_=>e.Name(m.Confidence)},
                e.Size(m.Cpu),e.Size(m.Gpu),FileIcon(r.Path),selected:selected.ContainsKey(r.Key),mark:Applicable(m)?Mark:null);
        });
    }

    [RelayCommand] void CategoryBar(MeterRow? row)
    {
        if(row?.Data is not ResourceType t)return;
        type=type==t?null:t;FindValue="";Schedule();
    }
    [RelayCommand] void ClearFilters(){type=null;FindValue="";Schedule();}
    void Mark(EvidenceRow row,bool value)
    {
        if(row.Data is not MemoryEstimate m || !Applicable(m))return;
        var key=m.Resource.Key;
        if(value)selected[key]=m;else selected.Remove(key);
        NotifyMark();
    }
    void NotifyMark()
    {
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(Picked));
        OnPropertyChanged(nameof(SelectionLabel));
    }
    [RelayCommand] public void ClearSelection()
    {
        selected.Clear();
        foreach(var row in Table.Rows)row.ShowPick(false);
        NotifyMark();
        if(Simulator)Schedule();
    }
    [RelayCommand] public Task SelectFilteredAsync()=>Run(L.MemAll,async ct=>
    {
        var visible=rows;
        var targets=await Task.Run(()=>visible.Where(Applicable).ToArray(),ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || !Estimates || visible!=rows)return;
        foreach(var m in targets)selected[m.Resource.Key]=m;
        foreach(var row in Table.Rows)if(row.Pickable)row.ShowPick(true);
        NotifyMark();
    });
}
