using System.Collections.Concurrent;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using static Atlas.Engineering.AutomationEvent;

namespace Atlas.Engineering;

public sealed record ImportBatch(string Schema,int Version,string Project,string Unity,long Utc,string[] Paths,bool Overflow);
public sealed record Observations(string[] Builds,AutomationSignal[] Signals,string[] Issues);

/// <summary>One bounded watch per enabled project. OS callbacks enqueue keys only. A single consumer
/// validates paths, folds bursts and reads the companion's local spool outside the UI thread.</summary>
public sealed class AutomationWatch:IDisposable
{
    readonly Project project;
    readonly HashSet<AutomationEvent> enabled;
    readonly List<FileSystemWatcher> sources=[];
    readonly Dictionary<string,long> slots=[];
    readonly AutomationInbox inbox=new();
    readonly Dictionary<string,(long Stamp,bool Readable)> reports=new(RelativePath.Comparer);
    readonly long started;
    readonly ConcurrentDictionary<string,byte> issues=new();
    long inspected;
    bool? active;
    volatile bool disposed;
    public bool Accepts(AutomationEvent kind)=>enabled.Contains(kind);
    public bool ObservesBuild=>Accepts(BuildFinished) || Accepts(BudgetExceeded) || Accepts(Regression);
    public bool Watching=>sources.Count>0;
    public int Pending=>inbox.Count;

    public AutomationWatch(Project item,RuleBook rules,long? since=null)
    {
        project=item;
        started=since??Units.Now;
        enabled=rules.Policy.Paused?[]:rules.Entries.Where(x=>x.Rule.Enabled).Select(x=>x.Rule.When).ToHashSet();
        if(enabled.Count==0)return;
        try
        {
            string root=SafeFileSystem.Root(item.Root);
            if(Accepts(EditorClosed))active=SafeFileSystem.EditorActive(root);
            if(Accepts(FileAdded) || Accepts(FileChanged) || Accepts(FileRemoved))Connect(root,"Assets");
            if(Accepts(SettingsChanged))Connect(root,"ProjectSettings");
            if(Accepts(PackagesChanged))Connect(root,"Packages");
        }
        catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){issues.TryAdd(AutomationEngine.Code(ex),0);}
    }
    void Connect(string root,string area)
    {
        try
        {
            var watcher=new FileSystemWatcher(SafeFileSystem.Root(SafeFileSystem.Child(root,area)))
            {
                IncludeSubdirectories=true,InternalBufferSize=32768,
                NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
            };
            sources.Add(watcher);
            watcher.Created+=(_,e)=>Receive(area,e.Name,FileAdded);
            watcher.Changed+=(_,e)=>Receive(area,e.Name,FileChanged);
            watcher.Deleted+=(_,e)=>Receive(area,e.Name,FileRemoved);
            watcher.Renamed+=(_,e)=>{Receive(area,e.OldName,FileRemoved);Receive(area,e.Name,FileAdded);};
            watcher.Error+=(_,_)=>issues.TryAdd("eventOverflow",0);
            watcher.EnableRaisingEvents=true;
        }
        catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){issues.TryAdd(AutomationEngine.Code(ex),0);}
    }

    void Receive(string area,string? name,AutomationEvent change)
    {
        if(disposed || string.IsNullOrEmpty(name))return;
        try
        {
            var path=Guard.Path(area+"/"+name.Replace('\\','/'));
            if(path.Split('/').Any(p=>p.StartsWith('.') || p.EndsWith('~')) ||
                path.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase))return;
            if(area=="Assets")
            {
                if(!AssetRules.ExpectsMeta(path))return;
            }
            else change=area=="Packages"?PackagesChanged:SettingsChanged;
            // Keep add and remove events even if only changes are enabled, for atomic-save folding.
            inbox.Add(change,new(path),Units.Now);
        }
        catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){issues.TryAdd("unsafe",0);}
    }

    public void Push(AutomationEvent kind,AutomationFacts? data=null,long? capture=null)
    {
        if(!disposed && enabled.Contains(kind))inbox.Add(kind,data??new(),Units.Now,capture:capture);
    }
    public void Suppress(IEnumerable<string> keys,long through)=>inbox.Suppress(keys,through);

    public Observations Poll(AutomationPolicy policy,long utc,CancellationToken ct,bool force=false)
    {
        ct.ThrowIfCancellationRequested();
        if(disposed || policy.Paused || enabled.Count==0)return new([],[],[]);
        List<string> builds=[];
        if(force || utc-inspected>=TimeSpan.TicksPerSecond*policy.PollSeconds)
        {
            inspected=utc;
            try
            {
                string root=SafeFileSystem.Root(project.Root);
                if(Accepts(EditorClosed))
                {
                    bool current=SafeFileSystem.EditorActive(root);
                    if(active==true && !current)Push(EditorClosed);
                    active=current;
                }
                if(ObservesBuild || Accepts(Imported))
                {
                    string library=SafeFileSystem.Child(root,"Library/SyncollapseAtlas");
                    if(Directory.Exists(library))
                    {
                        if(Accepts(Imported))ReadImports(root,library,utc,ct);
                        if(ObservesBuild)ReadBuilds(library,builds,ct);
                    }
                }
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){issues.TryAdd(AutomationEngine.Code(ex),0);}
        }
        if(inbox.Overflow>0)issues.TryAdd("eventOverflow",0);
        var signals=inbox.Take(project.Id,utc,policy).Where(x=>Accepts(x.Event)).ToArray();
        var problems=issues.Keys.Where(k=>issues.TryRemove(k,out _)).ToArray();
        return new([..builds],signals,problems);
    }

    void ReadBuilds(string folder,List<string> files,CancellationToken ct)
    {
        foreach(var path in Directory.EnumerateFiles(folder,"build-*.json",SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            long stamp=File.GetLastWriteTimeUtc(path).Ticks;
            if(stamp<started)continue;
            bool known=reports.TryGetValue(path,out var last);
            if(known && last.Stamp==stamp && last.Readable)continue;
            if(!known && reports.Count>=8192){issues.TryAdd("eventOverflow",0);break;}
            try
            {
                var full=SafeFileSystem.ExistingFile(path);
                // Retry a transiently locked report on the next poll. Report the same
                // failure only once, without blocking other builds in the folder.
                using var probe=Streams.Read(full);
                reports[path]=(stamp,true);
                files.Add(full);
                if(files.Count>=8)break;
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex))
            {
                reports[path]=(stamp,false);
                if(!known || last.Stamp!=stamp)issues.TryAdd(AutomationEngine.Code(ex),0);
            }
        }
    }

    void ReadImports(string root,string library,long utc,CancellationToken ct)
    {
        string spool=SafeFileSystem.Child(library,"imports");
        if(!Directory.Exists(spool))return;
        for(int i=0;i<16;i++)
        {
            ct.ThrowIfCancellationRequested();
            string name=$"batch-{i:D2}.json";
            try
            {
                string path=SafeFileSystem.Child(spool,name);
                if(!File.Exists(path))continue;
                long stamp=File.GetLastWriteTimeUtc(path).Ticks;
                if(stamp<started || slots.GetValueOrDefault(name)==stamp)continue;
                using var source=Streams.Read(path);
                slots[name]=stamp;
                Guard.Require(source.Length is >0 and <=Units.MiB,"invalidSignal");
                var doc=JsonSerializer.Deserialize<ImportBatch>(source,Exchange.Json)??throw new EngineeringException("invalidSignal");
                Guard.Require(doc is {Schema:"atlas.imports",Version:1,Paths.Length:>0 and <=4096} &&
                    doc.Utc>=started && doc.Utc<=utc+TimeSpan.TicksPerMinute && doc.Project==project.Name &&
                    doc.Unity==project.Info.Version,"invalidSignal");
                List<string> verified=[];
                foreach(var item in doc.Paths)
                {
                    ct.ThrowIfCancellationRequested();
                    string key=Guard.Path(item,true);
                    Guard.Require(key==item && AssetRules.IsAsset(key),"invalidSignal");
                    // Imported folders and assets removed in a later import can be absent.
                    if(AssetRules.ExpectsMeta(key) && File.Exists(SafeFileSystem.Child(root,key)))verified.Add(key);
                }
                if(doc.Overflow)issues.TryAdd("eventOverflow",0);
                foreach(string key in verified)inbox.Add(Imported,new(key),utc);
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex) || ex is JsonException)
            {issues.TryAdd("invalidSignal",0);}
        }
    }

    public void Dispose()
    {
        disposed=true;
        foreach(var source in sources)source.Dispose();
        sources.Clear();
    }
}
