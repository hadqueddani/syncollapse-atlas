using Atlas.Engineering;

namespace Atlas.Desktop;

public sealed partial class MemoryModel
{
    void InspectSession(object? data)
    {
        if(session is not {} s)
        {
            Inspect(L.MemGame,"","Memory",Title,[new("Unity Editor","Play Mode · ProfilerRecorder"),
                new(E.Source("DevelopmentPlayer"),"ProfilerRecorder · JSON v1")],[L.MemSessionCaveat],[Link(ShowReports,"Folder",FolderAsync)]);
            return;
        }
        var h=s.Capture.Header;
        var notes=new List<string>{L.MemSessionCaveat};
        if(h.Synthetic)notes.Insert(0,E.Message("synthetic"));
        if(s.SustainedGrowth)notes.Add(E.RuleText(Rule.SessionGrowth).Cause);
        var fields=new List<DetailField>();
        var links=new List<PageButton>();
        string title=h.Label,subtitle=h.Platform;
        if(data is SamplePoint p)
        {
            title=E.Duration(p.ElapsedMs)+"   ·   #"+p.Index;subtitle=p.Scene;
            PlotIndex=Array.FindIndex(Plot,x=>x.Data is SamplePoint v && v.Index==p.Index);
            OnPropertyChanged(nameof(PlotIndex));
            fields.Add(new("Frame",p.Frame.ToString("N0")));
            for(int i=0;i<Counters.Length;i++)fields.Add(new(Counters[i],E.Size(SampleValue(p,i)),i==counter));
            fields.Add(new("GC",Collections(p.Collections)));
            if(p.Inventory)
            {
                fields.Add(new(L.MemObjects,(s.Objects.GetValueOrDefault(p.Index)?.Length??0).ToString("N0")));
                links.Add(Link(L.MemSnapshot,"Memory",()=>
                {
                    to=p.Index;from=Math.Min(from,to);section=2;FindValue="";
                    return RefreshRows();
                },true));
            }
        }
        if(data is CounterRow row)
        {
            title=row.Title;
            subtitle=Comparing?L.EngDiff:L.MemUsed;
            void Stats(string label,CounterStats stats)
            {
                fields.Add(new(label+"  ·  "+L.MemSamples,stats.Count.ToString("N0")));
                fields.Add(new(L.MemMax,E.Size(stats.Peak),true));fields.Add(new(L.MemMean,E.Size(Mean(stats))));
                fields.Add(new(L.EngChange,E.Delta(stats.Delta)));
            }
            Stats(L.EngCapture,row.Values);
            if(row.Earlier!=null)
            {
                Stats(L.EngBaseline,row.Earlier);
                fields.Add(new(L.EngBaseline,Earlier?.Label??""));
            }
            else links.Add(Link(L.MemReadings,"List",()=>
            {
                section=0;counter=0;FindValue=row.Title;
                return RefreshRows();
            },true));
        }
        if(data is ObjectRow obj)
        {
            var o=obj.Value;
            title=o.Name==""?o.Id:o.Name;subtitle=o.Type;
            fields.Add(new(L.MemNative,E.Size(o.NativeBytes),true));
            if(obj.Delta.HasValue)fields.Add(new(obj.State,E.Delta(obj.Delta),true));
            fields.Add(new(L.EngShared,E.Size(o.SharedBytes)));
            fields.Add(new(T("Retained","Retenida"),E.Size(o.RetainedBytes)));
            fields.Add(new(L.MemMethod,o.Method.Length>0?o.Method:"Profiler.GetRuntimeMemorySizeLong"));
            fields.Add(new("ID",o.Id));
            if(o.Path.Length>0){fields.Add(new(L.EngSource,o.Path));links.AddRange(FileLinks(o.Path));}
        }
        fields.Add(new(L.MemOrigin,E.Source(h.Origin)+"  ·  "+E.Time(h.Utc)));
        fields.Add(new(E.Message("platform"),h.Platform+"   ·   Unity "+E.Source(h.Unity)));
        if(h.Options!="")fields.Add(new(L.MemConfig,h.Options));
        if(h.BuildId!="")fields.Add(new("Build ID",h.BuildId));
        Inspect(title,subtitle,"Memory",L.MemObserve,fields,notes,links);
    }
}
