using Atlas.Analytics;
using Atlas.Backups;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;

namespace Atlas.Engineering;

public sealed class AutomationEffects(AtlasDatabase database,EngineeringStore store,AutomationInputs inputs,
    AutomationMedia media,Scanner scanner,DiagnosticService diagnostics,BackupService backups,ProjectVersions versions,
    ProjectDiff compare,OptimizationAnalysis optimization,AssetIntelligence intelligence,EventReports reports,LocalState state)
    :IAutomationEffects
{
    public Task<AutomationSignal> InspectAsync(AutomationTarget target,AutomationSignal input,AutomationRule[] rules,
        CancellationToken ct,IProgress<WorkProgress>? progress)=>inputs.InspectAsync(target,input,rules,ct,progress);

    public async Task<StepReceipt> ExecuteAsync(ExecutionContextInfo context,ActionPlan action,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var target=context.Target;
        var project=inputs.Current(target);
        var progress=context.Progress;
        var id=project.Id;
        var step=action.Step;
        string output=step.NeedsOutput?context.Policy.ValidateOutput(project,state.Home):"";
        switch(step.Action)
        {
            case AutoAction.Notify:
            case AutoAction.Log:
                // Notification content is delivered by Desktop from the committed action log.
                return new(step.Parameter==""?context.Rule:step.Parameter);
            case AutoAction.Tag:
                var tags=project.Tags.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
                if(!tags.Contains(step.Parameter,StringComparer.OrdinalIgnoreCase))
                {
                    Guard.Require(tags.Length<32,"tagLimit");
                    database.Organize(id,project.Favorite,string.Join(", ",tags.Append(step.Parameter)),project.Archived);
                }
                return new(step.Parameter);
            case AutoAction.Review:
            case AutoAction.OptimizeRequest:
            {
                int added=store.RequestReview(id,context.Run,action,context.Policy,ct);
                return new(added.ToString(),Skip:added==0?"alreadyQueued":"");
            }
            case AutoAction.Queue:
            case AutoAction.ConvertCopy:
            case AutoAction.InspectMedia:
                return await media.RunAsync(context,action,output,ct);
            case AutoAction.Backup:
            {
                Guard.Require(!SafeFileSystem.EditorActive(project.Root),"editorActive");
                var archive=await backups.CreateAsync(project,output,new(),ct,progress);
                Guard.Require(archive.Status=="verified","verification");
                return new(archive.Key,archive.Location,[AutomationSignal.For(id,AutomationEvent.BackupFinished)]);
            }
            case AutoAction.Snapshot:
            {
                var snap=await versions.CaptureAsync(project,context.Rule+"  ·  "+DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"),
                    target.Snapshots??new(),target.Git,ct,progress,settings:new(target.IncludeGenerated,VerifyAll:true));
                return new("#"+snap.Id);
            }
            case AutoAction.Scan:
            {
                var scan=await scanner.ScanAsync(project,ct,progress);
                return new(scan.Count.ToString(),Events:[AutomationSignal.For(id,AutomationEvent.Scanned,
                    new AutomationFacts(ProjectBytes:scan.Bytes,Growth:project.ScannedUtc>0?scan.Bytes-project.TotalBytes:null))]);
            }
            case AutoAction.Diagnose:
            {
                var previous=Broken(id,ct);
                await scanner.ScanAsync(project,ct,progress);
                int issues=await diagnostics.CheckAsync(project,target.Options,DiagnosticService.Problems,ct,progress);
                int duplicates=await diagnostics.CheckAsync(project,target.Options,DiagnosticService.Duplicates,ct,progress);
                List<AutomationSignal> events=[];
                var fresh=Broken(id,ct);
                fresh.ExceptWith(previous);
                if(fresh.Count>0)
                {
                    foreach(var batch in fresh.Select(x=>x.Path).Distinct(RelativePath.Comparer).Chunk(context.Policy.Batch))
                        events.Add(AutomationSignal.For(id,AutomationEvent.BrokenReferences,batch.Select(path=>
                            new AutomationFacts(path,Diagnostic:Severity.Warning,Broken:fresh.Count)).ToArray()));
                }
                if(duplicates>0)
                    events.Add(AutomationSignal.For(id,AutomationEvent.Duplicates,new AutomationFacts(Duplicates:duplicates)));
                return new($"{issues} / {duplicates}",Events:[..events.Take(128)]);
            }
            case AutoAction.Compare:
            {
                var comparison=await Compare(target,ct,progress);
                return new(comparison.Changes.Length.ToString());
            }
            case AutoAction.Dependencies:
            {
                var graph=await Usage(target,ct,progress);
                return new(graph.Links.ToString());
            }
            case AutoAction.Recommend:
            {
                await scanner.ScanAsync(project,ct,progress);
                project=inputs.Current(target);
                var strategy=target.Strategy??OptimizationProfile.Defaults[0];
                var profile=target.Platform??PlatformProfile.Defaults.First(x=>x.Target==strategy.Platform);
                var selection=target.Selections;
                Capture? Get(EvidenceKind kind,long? key)=>key.HasValue?store.FindCapture(id,kind,key.Value):null;
                var request=new AnalysisRequest(strategy with {Platform=profile.Target},profile,target.BuildBudget??new(),
                    Get(EvidenceKind.Inventory,selection?.Inventory),Get(EvidenceKind.Build,selection?.Build),
                    Session:Get(EvidenceKind.Session,selection?.Memory),Git:target.Git,
                    Performance:Get(EvidenceKind.Performance,selection?.Performance) is {} take && profile.Matches(take.Header.Platform)?take:null,
                    Frames:target.Frames,Usage:target.Usage);
                var advice=await optimization.RunAsync(project,target.Options,request,ct,progress);
                var choices=advice.Items.Where(x=>!x.OutputPath && x.Path!="" && AssetRules.IsAsset(x.Path))
                    .OrderByDescending(x=>x.Priority).DistinctBy(x=>x.Path).Take(50).ToArray();
                int n=store.Recommendations(id,context.Run,choices,context.Policy,ct);
                return new($"{n} / {advice.Items.Length}");
            }
            case AutoAction.Report:
            {
                var type=Enum.Parse<AutoReport>(step.Parameter);
                var options=new ReportOptions(target.Options.Language=="es",true);
                EngineeringBook book;
                if(type==AutoReport.Comparison)book=EngineeringBook.Diff(await Compare(target,ct,progress),options);
                else if(type==AutoReport.Dependencies)book=EngineeringBook.Usage(await Usage(target,ct,progress),null,options);
                else book=await reports.Generate(type,context,options,ct);
                var file=await reports.Export(book,output,ct,progress);
                return new(type.ToString(),file);
            }
            default:throw new EngineeringException("invalidAction");
        }
    }

    HashSet<(string Path,string Id)> Broken(long id,CancellationToken ct)=>
        database.ReadFindings(id,DiagnosticService.Problems,ct).Where(x=>x.Code=="unresolved" && AssetRules.IsAsset(x.Path))
            .Select(x=>(x.Path,x.Detail)).ToHashSet();

    async Task<UsageGraph> Usage(AutomationTarget target,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        await scanner.ScanAsync(inputs.Current(target),ct,progress);
        return await intelligence.AnalyzeAsync(inputs.Current(target),target.Usage??new(),ct,progress);
    }

    async Task<ProjectComparison> Compare(AutomationTarget target,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        var p=inputs.Current(target);
        var latest=store.Snapshots(p.Id,ct).FirstOrDefault()??throw new EngineeringException("needSnapshot");
        return await compare.CompareAsync(p,latest.Source,new(),target.Git,ct,progress,new(latest.Stamp.Generated,true));
    }
}
