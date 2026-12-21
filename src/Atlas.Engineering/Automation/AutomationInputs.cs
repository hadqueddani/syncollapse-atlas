using Atlas.Analytics;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;

namespace Atlas.Engineering;

public sealed record ModelFacts(long Triangles,long? EstimatedBytes);
public delegate Task<ModelFacts> GeometryFacts(string path,CancellationToken ct);

/// <summary>All file facts come from validated inputs. No asset import, command from a rule,
/// cache mutation or change to a project is required to evaluate conditions.</summary>
public sealed class AutomationInputs(AtlasDatabase db,LocalState home,MediaProbe probe,EngineDiscovery discovery,
    GeometryFacts? geometry=null)
{
    public async Task<AutomationSignal> InspectAsync(AutomationTarget target,AutomationSignal input,AutomationRule[] rules,
        CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        input.Validate();
        var project=Current(target);
        string root=SafeFileSystem.Root(project.Root);
        var fields=rules.SelectMany(r=>RuleFields.Nodes(r.If)).Select(x=>x.Field).ToHashSet();
        bool Needs(RuleFact f)=>fields.Contains(f);
        string[] tags=project.Tags.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        long? free=Needs(RuleFact.FreeGiB)?new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace:null;
        var platform=target.Platform??PlatformProfile.Defaults[0];
        bool git=Needs(RuleFact.Git) || rules.Any(r=>r.Availability==Availability.GitClean);
        GitCondition? state=null;
        if(git)
        {
            var trust=await GitPreflight.ReadAsync(project,target.Git,ct).ConfigureAwait(false);
            state=trust.State switch
            {
                "dirty"=>GitCondition.Modified,"clean"=>GitCondition.Clean,"none"=>GitCondition.None,
                "conflict"=>GitCondition.Conflict,_=>null
            };
        }
        var unity=SafeFileSystem.EditorActive(root)?UnityCondition.Open:UnityCondition.Closed;
        var items=input.Items.Length==0?[new AutomationFacts()]:input.Items;
        var keys=items.Select(x=>x.Path).ToHashSet(RelativePath.Comparer);
        var severity=new Dictionary<string,Severity>(RelativePath.Comparer);
        int? broken=null,duplicates=null;
        if((Needs(RuleFact.Diagnostic) || Needs(RuleFact.Broken)) && db.LastCheck(project.Id,DiagnosticService.Problems)>0)
        {
            broken=0;
            foreach(var finding in db.ReadFindings(project.Id,DiagnosticService.Problems,ct))
            {
                if(finding.Code=="unresolved")broken++;
                void See(string path)
                {
                    if(keys.Contains(path) && (!severity.TryGetValue(path,out var s) || s<finding.Severity))severity[path]=finding.Severity;
                }
                See(finding.Path);See("");
            }
        }
        if(Needs(RuleFact.DuplicateCount) && db.LastCheck(project.Id,DiagnosticService.Duplicates)>0)
            duplicates=db.ReadFindings(project.Id,DiagnosticService.Duplicates,ct).Count();
        var risks=new Dictionary<string,Risk>(RelativePath.Comparer);
        if(Needs(RuleFact.Risk) && target.Recommendations is {} batch && batch.Project==project.Id && batch.Scanned==project.ScannedUtc)
            foreach(var advice in batch.Items.Where(x=>!x.OutputPath))
            {
                foreach(string path in advice.Files.Append(""))
                    if(keys.Contains(path) && (!risks.TryGetValue(path,out var old) || old<advice.Risk))risks[path]=advice.Risk;
            }
        var estimates=new Dictionary<string,long>(RelativePath.Comparer);
        if(Needs(RuleFact.MemoryMiB) && target.Estimates is {} result && result.Project==project.Id && result.Scanned==project.ScannedUtc)
        {
            if(result.Totals.Cpu.HasValue)estimates[""]=result.Totals.Cpu.Value;
            foreach(var estimate in result.Items)
            {
                if(!keys.Contains(estimate.Resource.Path) || (estimate.Resident??estimate.Cpu) is not {} bytes)continue;
                estimates[estimate.Resource.Path]=checked(estimates.GetValueOrDefault(estimate.Resource.Path)+bytes);
            }
        }
        var facts=new List<AutomationFacts>();
        Capabilities? caps=null;
        var gate=new ProgressGate(progress);
        var wanted=fields.Any(RuleFields.Media) || Needs(RuleFact.MemoryMiB);
        foreach(var candidate in items)
        {
            ct.ThrowIfCancellationRequested();
            string key=candidate.Path;
            gate.Report("ruleFacts",facts.Count,items.Length,key);
            var item=candidate with
            {
                Git=state,Unity=unity,Tags=tags,FreeBytes=free,Platform=candidate.Platform??platform.Target.ToString(),
                ProjectBytes=project.ScannedUtc>0?project.TotalBytes:candidate.ProjectBytes,
                Broken=candidate.Broken??broken,Duplicates=candidate.Duplicates??duplicates,
                Diagnostic=severity.TryGetValue(key,out var s)?s:candidate.Diagnostic,
                Risk=risks.TryGetValue(key,out var risk)?risk:candidate.Risk,
                EstimatedBytes=estimates.TryGetValue(key,out long n)?n:candidate.EstimatedBytes
            };
            if(key!="")
            {
                var kind=AssetRules.Classify(key);
                item=item with {Resource=kind};
                if(input.Event!=AutomationEvent.FileRemoved &&
                    !(input.Event is AutomationEvent.PackagesChanged or AutomationEvent.SettingsChanged &&
                        !File.Exists(SafeFileSystem.Child(root,key))))
                {
                    string file=SafeFileSystem.Child(root,key);
                    if(!File.Exists(file))throw new EngineeringException("missing");
                    var entry=SafeFileSystem.Stat(root,key);
                    item=item with {Bytes=entry.Bytes,GitOversize=entry.Bytes>target.Options.GitLimitMiB*Units.MiB};
                    try
                    {
                        if(wanted && Formats.Category(Formats.Suffix(key))!=null)
                        {
                            caps??=await discovery.SelectAsync(target.Options.ConverterExecutable,ct);
                            var info=await probe.InspectAsync(file,caps,ct);
                            item=item with {Width=info.Width>0?info.Width:null,Height=info.Height>0?info.Height:null,
                                Seconds=info.Duration>0?info.Duration:null,Bitrate=info.BitRate>0?info.BitRate:null,
                                Channels=info.Channels>0?info.Channels:null,SampleRate=info.SampleRate>0?info.SampleRate:null};
                            if(Needs(RuleFact.MemoryMiB))
                            {
                                var indexed=new IndexedAsset(new(key,entry.Bytes,entry.Utc,kind,Origin.Source),"",0,0,false,false);
                                var meta=SafeFileSystem.Child(root,key+".meta");
                                var spec=ImporterHints.Read(indexed,info,File.Exists(meta)?Streams.Text(meta,160*1024):"",platform,"");
                                var estimate=MemoryEstimator.Estimate(spec,platform);
                                item=item with {EstimatedBytes=estimate.Resident??estimate.Cpu??item.EstimatedBytes};
                            }
                        }
                        if(geometry!=null && kind==AssetKind.Model && (Needs(RuleFact.Triangles) || Needs(RuleFact.MemoryMiB)))
                        {
                            var model=await geometry(file,ct);
                            item=item with {Triangles=model.Triangles,EstimatedBytes=model.EstimatedBytes??item.EstimatedBytes};
                        }
                    }
                    catch(Exception ex) when(ex is MediaException or TimeoutException || SafeFileSystem.Recoverable(ex))
                    {home.Log("rule-metadata",ex);}
                    SafeFileSystem.RequireUnchanged(root,entry);
                }
            }
            facts.Add(item);
        }
        return input with {Items=[..facts]};
    }

    public Project Current(AutomationTarget target)
    {
        var p=db.Get(target.Project.Id);
        if(p==null || !RelativePath.Comparer.Equals(p.Root,target.Project.Root) || p.Archived)
            throw new EngineeringException("projectMismatch");
        return p;
    }
}
