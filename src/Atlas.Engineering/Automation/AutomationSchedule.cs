using Atlas.Core;

namespace Atlas.Engineering;

/// <summary>Run only while Atlas is active. Claim a due slot by comparing its persisted value,
/// and coalesce missed runs. An idle period arms only once until input resumes.</summary>
public sealed class AutomationSchedule(EngineeringStore store)
{
    readonly HashSet<(long Project,string Id)> started=[],idle=[];
    public void DeferStartup(long project,RuleBook book)
    {
        foreach(var entry in book.Entries)
            if(entry.Rule is {Enabled:true,Schedule.Frequency:Cadence.Startup})started.Add((project,entry.Rule.Id));
    }

    public AutomationSignal[] Due(long project,RuleBook book,long utc,TimeSpan? inactive,bool? onPower,CancellationToken ct)
    {
        if(book.Policy.Paused)return [];
        List<AutomationSignal> events=[];
        foreach(var entry in book.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var rule=entry.Rule;
            if(!rule.Enabled || rule.Schedule is not {} schedule)continue;
            var id=(project,rule.Id);
            string? reason=null;
            if(schedule.Frequency==Cadence.Startup)
            {
                if(!started.Add(id))continue;
            }
            else if(schedule.Frequency==Cadence.Idle)
            {
                if(inactive==null)continue;
                if(inactive.Value.TotalMinutes<schedule.IdleMinutes){idle.Remove(id);continue;}
                if(!idle.Add(id))continue;
            }
            else
            {
                if(entry.Due>utc)continue;
                var next=schedule.Check(entry.Due==0?null:entry.Due,utc);
                if(!store.Advance(project,entry,next.Next??0) || !next.Fire && !next.Skipped)continue;
                if(next.Skipped)reason="missed";
            }
            events.Add(new(project,AutomationEvent.Schedule,[],utc,rule.Id,OnPower:onPower,Block:reason));
        }
        return [..events];
    }
}

public sealed class AutomationInbox
{
    readonly Lock gate=new();
    readonly Dictionary<(AutomationEvent,string),Pending> pending=[];
    readonly Dictionary<string,long> suppressed=new(RelativePath.Comparer);
    int dropped;
    public const int Limit=16384;
    sealed record Pending(AutomationEvent Event,AutomationFacts Data,long First,long Last,string? Report,long? Capture);
    public int Count{get{lock(gate)return pending.Count;}}
    public int Overflow{get{lock(gate)return dropped;}}
    public void Suppress(IEnumerable<string> paths,long through)
    {
        lock(gate)
        {
            foreach(var path in paths.Take(Limit))suppressed[Guard.Path(path)]=through;
            foreach(var key in pending.Where(p=>suppressed.ContainsKey(p.Value.Data.Path)).Select(p=>p.Key).ToArray())pending.Remove(key);
            if(suppressed.Count>Limit)
                foreach(var stale in suppressed.OrderBy(x=>x.Value).Take(suppressed.Count-Limit).ToArray())suppressed.Remove(stale.Key);
        }
    }

    public void Add(AutomationEvent kind,AutomationFacts data,long now,string? report=null,long? capture=null)
    {
        if(data.Path.Length>0)Guard.Path(data.Path);
        string token=report??capture?.ToString()??data.Path;
        lock(gate)
        {
            if(suppressed.TryGetValue(data.Path,out var expiry) && expiry>=now)return;
            if(kind==AutomationEvent.FileChanged && pending.ContainsKey((AutomationEvent.FileAdded,token)))
                kind=AutomationEvent.FileAdded;
            if(kind==AutomationEvent.FileRemoved)
            {
                pending.Remove((AutomationEvent.FileChanged,token));
                if(pending.Remove((AutomationEvent.FileAdded,token)))return;
            }
            else if(kind==AutomationEvent.FileAdded && pending.Remove((AutomationEvent.FileRemoved,token)))kind=AutomationEvent.FileChanged;
            pending.TryGetValue((kind,token),out var item);
            if(item==null && pending.Count>=Limit){dropped++;return;}
            pending[(kind,token)]=new(kind,data,item?.First??now,now,report,capture);
        }
    }
    public AutomationSignal[] Take(long project,long now,AutomationPolicy policy,int maxBatches=8)
    {
        policy.Validate();
        Guard.Require(maxBatches is >0 and <=1024,"invalidSignal");
        List<AutomationSignal> ready=[];
        lock(gate)
        {
            foreach(var key in suppressed.Where(x=>x.Value<now).Select(x=>x.Key).ToArray())suppressed.Remove(key);
            if(dropped>0)
            {
                var lost=pending.Values.FirstOrDefault();
                if(lost!=null)ready.Add(new(project,lost.Event,[],now,Block:"eventOverflow"));
                dropped=0;
            }
            var threshold=TimeSpan.TicksPerMillisecond*policy.DebounceMs;
            var items=pending.Where(p=>now-p.Value.Last>=threshold || now-p.Value.First>=threshold*6)
                .OrderBy(p=>p.Value.First).GroupBy(p=>(p.Value.Event,p.Value.Report,p.Value.Capture));
            foreach(var kind in items)
            foreach(var chunk in kind.Chunk(policy.Batch))
            {
                if(ready.Count>=maxBatches)return [..ready];
                foreach(var pair in chunk)pending.Remove(pair.Key);
                ready.Add(new(project,kind.Key.Event,[..chunk.Select(x=>x.Value.Data)],chunk[0].Value.First,
                    Report:kind.Key.Report,Capture:kind.Key.Capture));
            }
        }
        return [..ready];
    }
}
