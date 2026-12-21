using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class AssetIntelligence
{
    sealed partial class Resolver
    {
        void Sessions()
        {
            if(options.SessionCount==0 && includePerformance==null)return;
            var sessions=new PerformanceSessions(store);
            var performances=options.SessionCount>0?store.History(project.Id,EvidenceKind.Performance,options.SessionCount).ToList():[];
            if(includePerformance is {} wanted && performances.All(x=>x.Id!=wanted))
                performances.Insert(0,store.FindCapture(project.Id,EvidenceKind.Performance,wanted)??throw new EngineeringException("stale"));
            foreach(var capture in performances)
            {
                foreach(var e in sessions.Events(capture,ct))
                {
                    if(e.Type is not (PerformanceEventType.Scene or PerformanceEventType.Loading or PerformanceEventType.Asset or PerformanceEventType.Resident))continue;
                    var item=Observed(e.Guid,e.Path);
                    bool inferred=false;
                    if(item==null && e.Path=="" && e.Guid=="")
                    {
                        List<UsageNode>? matches=e.Type switch
                        {
                            PerformanceEventType.Scene=>Aliased(LoaderKind.Scene,e.Detail),
                            PerformanceEventType.Asset=>Aliased(LoaderKind.Resources,e.Detail)??Aliased(LoaderKind.Address,e.Detail),
                            _=>null
                        };
                        if(matches is {Count:1}){item=matches[0];inferred=true;}
                    }
                    if(item==null)continue;
                    Observe(item,capture,e.Scene,e.Detail,e.Index,e.FileId,e.Type==PerformanceEventType.Resident,inferred);
                }
            }
            if(options.SessionCount==0)return;
            foreach(var capture in store.History(project.Id,EvidenceKind.Session,options.SessionCount))
            {
                var scenes=new Dictionary<int,string>();
                foreach(var (kind,row) in store.Tagged(capture,ct))
                {
                    if(kind=="sample")
                    {
                        var sample=Exchange.Read<SamplePoint>(row);
                        if(sample.Inventory)scenes[sample.Index]=sample.Scene;
                    }
                    else if(kind=="object")
                    {
                        var o=Exchange.Read<ObjectObservation>(row);
                        if(paths.TryGetValue(o.Path,out var asset))
                            Observe(asset,capture,scenes.GetValueOrDefault(o.Index,""),o.Type+" · "+o.Name,o.Index,null,true,false);
                    }
                }
            }
            foreach(var capture in store.History(project.Id,EvidenceKind.Build,options.SessionCount))
            {
                HashSet<UsageNode> seen=[];
                foreach(var (kind,row) in store.Tagged(capture,ct))
                {
                    if(kind is not ("asset" or "scene" or "member"))continue;
                    var part=Exchange.Read<BuildPart>(row);
                    var item=Observed(part.Guid,part.Path);
                    if(item==null || !seen.Add(item))continue;
                    var stale=Historical(item,capture);
                    item.Note(new(stale?UsageSignal.Historical:UsageSignal.Build,capture.Header.Platform+" · "+part.Path,
                        stale?Confidence.Uncertain:Confidence.Confirmed,Session:capture.Id));
                    if(!stale){item.Packed=true;item.EntryPoint=true;}
                }
            }
        }
        UsageNode? Observed(string guid,string path)
        {
            if(guid!="" && byGuid.TryGetValue(guid,out var matches) && matches.Count==1)return matches[0];
            if(!paths.TryGetValue(path,out var direct))return null;
            if(guid!="" && !guid.Equals(direct.Guid,StringComparison.OrdinalIgnoreCase))
            {
                direct.Note(new(UsageSignal.Historical,guid,Confidence.Uncertain));
                return null;
            }
            return direct;
        }
        static bool Historical(UsageNode item,Capture capture)=>capture.Header.Synthetic ||
            item.File.ModifiedUtc>capture.Header.Utc || item.Source.MetaModified>capture.Header.Utc;
        void Observe(UsageNode item,Capture capture,string scene,string detail,int index,long? fileId,bool resident,bool inferred)
        {
            Guard.Require(observations.Count<ObservationLimit,"largeGraph");
            bool stale=Historical(item,capture);
            observations.Add(new(item,capture,scene,detail,index,fileId,stale,inferred));
            item.Note(new(stale?UsageSignal.Historical:resident?UsageSignal.Resident:UsageSignal.Observed,
                detail,stale?Confidence.Uncertain:inferred?Confidence.Inferred:Confidence.Confirmed,
                FileId:fileId,Session:capture.Id,Scene:scene));
            if(!stale && !inferred){item.Observed=true;item.EntryPoint=true;}
            else if(!stale && inferred)item.HasDynamic=true;
        }
    }
}
