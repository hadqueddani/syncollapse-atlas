using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;
using Atlas.Unity;
using Microsoft.Extensions.DependencyInjection;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public sealed class AutomationEffectsTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static AutomationRule Rule(AutomationEvent when,params RuleStep[] actions)=>
        new(AutomationRule.NewId(),"Señal privada",when,RuleTest.Always,actions,Enabled:true,CooldownSeconds:0);

    sealed class Workspace:IDisposable
    {
        public MediaLab Lab {get;}=new();
        public Fixture Files=>Lab.Fixture;
        public ServiceProvider Services {get;}
        public EngineeringStore Store=>Services.GetRequiredService<EngineeringStore>();
        public AutomationEngine Engine=>Services.GetRequiredService<AutomationEngine>();
        public AtlasDatabase Catalog=>Services.GetRequiredService<AtlasDatabase>();
        public Project Project {get;}
        public long Id=>Project.Id;
        public Workspace(params AutomationRule[] rules)
        {
            Services=App.BuildServices(Lab.State,new TestInteraction());
            Project=Catalog.Register(new ProjectProbe().Inspect(Files.Project));
            Store.Rules(Id,true);
            Store.SaveAutomationPolicy(Project,new(Files.Destination));
            Store.SaveRules(Id,rules,true,Ct);
        }
        public Task<AutomationRun[]> Signal(AutomationEvent when,bool dry=false,string path="",long? capture=null)=>
            Engine.DispatchAsync(new(Project,new()),AutomationSignal.For(Id,when,new AutomationFacts(path)) with {Capture=capture},Ct,simulate:dry);
        public void Dispose(){Services.Dispose();Lab.Dispose();}
    }

    [Fact]
    public async Task PreflightExaminesTheLastPathAndReusesOnlyOneProjectSnapshotPerOperation()
    {
        var rule=Rule(AutomationEvent.BeforeOptimization,new(AutoAction.Snapshot),new(AutoAction.Notify,"saved"))
            with {If=new(RuleFact.Extension,Value:"obj"),CooldownSeconds=120};
        using var w=new Workspace(rule);
        var target=new AutomationTarget(w.Project,new());
        const string final="Assets/Final.obj";
        var keys=Enumerable.Range(0,260).Select(i=>"Assets/Note-"+i+".txt").Append(final).ToArray();
        foreach(var key in keys)w.Files.Put(key,key==final?MeshImportTests.Quad:"test");
        var alerts=await w.Engine.BeforeChangesAsync(target,keys,Ct);
        Assert.Equal("saved",Assert.Single(alerts));
        var snap=Assert.Single(w.Store.Snapshots(w.Id,Ct));
        var tree=await w.Services.GetRequiredService<ProjectVersions>().ReadAsync(w.Project,snap.Source,null,Ct);
        Assert.All(keys,k=>Assert.NotNull(tree.Find(k)));
        var history=w.Store.Runs(w.Id,Ct).Select(r=>w.Store.RunDetail(w.Id,r.Id)).ToArray();
        Assert.Single(history.Select(h=>h.Batch).Distinct());
        Assert.Equal(keys.Length,history.Sum(h=>h.Files));
        Assert.Equal(final,Assert.Single(Assert.Single(history.SelectMany(r=>r.Actions),a=>a.Step.Action==AutoAction.Snapshot).Paths));

        // A previous operation cannot satisfy this one. The matching rule is still cooling down.
        Assert.Equal("preflightFailed",(await Assert.ThrowsAsync<EngineeringException>(()=>
            w.Engine.BeforeChangesAsync(target,[final],Ct))).Code);
        Assert.Single(w.Store.Snapshots(w.Id,Ct));

        w.Store.SaveRules(w.Id,[rule with {If=RuleTest.Always,CooldownSeconds=0}],true,Ct);
        Assert.Single(await w.Engine.BeforeChangesAsync(target,keys,Ct));
        Assert.Equal(2,w.Store.Snapshots(w.Id,Ct).Length);
        Assert.Contains(w.Store.Runs(w.Id,Ct),row=>row.Reason=="coveredInBatch");
    }

    [Fact]
    public async Task PreflightFailsClosedOnUnavailableEvidenceInEitherBranchAndOnReadFailure()
    {
        var rule=Rule(AutomationEvent.BeforeOptimization,new RuleStep(AutoAction.Notify)) with
        {
            If=new(RuleFact.Triangles,TestOp.Greater,"1"),Else=[new(AutoAction.Snapshot)]
        };
        using var w=new Workspace(rule);
        var target=new AutomationTarget(w.Project,new());
        const string bad="Assets/Damaged.obj";
        w.Files.Put(bad,"not a model");
        async Task Deny(string file)
        {
            var error=await Assert.ThrowsAsync<EngineeringException>(()=>w.Engine.BeforeChangesAsync(target,[file],Ct));
            Assert.Equal("preflightFailed",error.Code);
            Assert.Empty(w.Store.Snapshots(w.Id,Ct));
        }
        await Deny(bad);
        Assert.Equal("missingFact",Assert.Single(w.Store.Runs(w.Id,Ct)).Reason);
        await Deny("Assets/Unknown.obj");
        Assert.Contains(w.Store.Runs(w.Id,Ct),r=>r.Reason=="missing");
        w.Store.SaveRules(w.Id,[rule with {Then=[new(AutoAction.Snapshot)],Else=null}],true,Ct);
        await Deny(bad);
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>w.Engine.BeforeChangesAsync(target,[bad],cancel.Token));
    }

    [Fact]
    public async Task PreflightUsesTheSelectedGeneratedScopeAndRejectsUnexpectedPaths()
    {
        using var w=new Workspace(Rule(AutomationEvent.BeforeOptimization,new RuleStep(AutoAction.Snapshot)));
        var target=new AutomationTarget(w.Project,new(),IncludeGenerated:true);
        const string key="Logs/Editor.log";
        w.Files.Put(key,"synthetic");
        foreach(var path in new[]{".git/config","Library/.git/HEAD"})
            Assert.Equal("invalidSignal",(await Assert.ThrowsAsync<EngineeringException>(()=>
                w.Engine.BeforeChangesAsync(target,[path],Ct))).Code);
        await Assert.ThrowsAsync<InvalidDataException>(()=>
            w.Engine.BeforeChangesAsync(target,["Assets/../../untrusted"],Ct));
        Assert.Empty(w.Store.Snapshots(w.Id,Ct));
        await w.Engine.BeforeChangesAsync(target,[key],Ct);
        var snap=Assert.Single(w.Store.Snapshots(w.Id,Ct));
        var tree=await w.Services.GetRequiredService<ProjectVersions>().ReadAsync(w.Project,snap.Source,null,Ct);
        Assert.NotNull(tree.Find(key));
    }

    [Fact]
    public async Task ModelThresholdUsesImportedTriangleCountAndEstimatedVertexBuffers()
    {
        var rule=Rule(AutomationEvent.FileAdded,new RuleStep(AutoAction.Log,"costly")) with
            {If=new(RuleFact.Triangles,TestOp.Greater,"1")};
        using var w=new Workspace(rule);
        const string key="Assets/Pier.obj";
        w.Files.Put(key,MeshImportTests.Quad);
        var inputs=w.Services.GetRequiredService<AutomationInputs>();
        var signal=AutomationSignal.For(w.Id,AutomationEvent.FileAdded,new AutomationFacts(key));
        var evaluation=await inputs.InspectAsync(new(w.Project,new()),signal,[rule],Ct,null);
        var facts=Assert.Single(evaluation.Items);
        Assert.Equal(2,facts.Triangles);
        Assert.Equal(140,facts.EstimatedBytes);
        Assert.Single(await w.Signal(AutomationEvent.FileAdded,true,key));
    }

    [Fact]
    public async Task TypedMediaTriggerPreviewsQueuesAndConvertsOneVerifiedExternalCopy()
    {
        var rule=Rule(AutomationEvent.FileAdded,new(AutoAction.Queue),new(AutoAction.ConvertCopy,"Game Textures"),
            new(AutoAction.OptimizeRequest,"Scale review")) with {If=new(RuleFact.Resolution,TestOp.Greater,"2048")};
        using var w=new Workspace(rule,Rule(AutomationEvent.Converted,new RuleStep(AutoAction.Log,"converted")));
        const string key="Assets/arte prueba.png";
        string file=w.Lab.Png(key,2100,250);
        var hash=await Streams.HashAsync(file,Ct);
        var preview=Assert.Single(await w.Signal(AutomationEvent.FileAdded,true,key));
        Assert.Equal(RuleState.Simulated,preview.State);
        Assert.Equal("2100",Assert.Single(Assert.Single(preview.Decisions).Tests).Actual);
        Assert.Empty(w.Store.Runs(w.Id,Ct));
        Assert.Empty(w.Lab.Db.Pending());
        Assert.Empty(w.Store.Requests(w.Id,Ct));
        Assert.Empty(Directory.GetFileSystemEntries(w.Files.Destination));
        var done=await w.Signal(AutomationEvent.FileAdded,false,key);
        Assert.True(done[0].State==RuleState.Completed,Exchange.Pack(done[0]));
        Assert.Equal(AutomationEvent.Converted,done[1].Event);
        Assert.Equal(file,Assert.Single(w.Lab.Db.Pending()).Source.Path);
        Assert.Equal(key,Assert.Single(w.Store.Requests(w.Id,Ct)).Path);
        var job=Assert.Single(w.Lab.Db.History());
        Assert.True(job.Verified);
        Assert.True(RelativePath.Under(job.Result!.Path,w.Files.Destination));
        Assert.Equal(2048,job.Result.Info.Width);
        Assert.Equal(hash,await Streams.HashAsync(file,Ct));
    }

    [Fact]
    public async Task PostBuildReadsActualFrameSeriesAndScansStorageWithoutLeakingIdentifiers()
    {
        using var w=new Workspace(Rule(AutomationEvent.BuildFinished,new(AutoAction.Report,"Summary"),new(AutoAction.Notify)));
        var header=new CaptureHeader("atlas.build",1,"header",Units.Now,"Windows","Unity","6000.3.8f1","MiSecreto",
            "Development","DetailedBuildReport",1000,null,null,2430,true,"Succeeded",true);
        var capture=await w.Services.GetRequiredService<BuildImporter>().ImportAsync(w.Project,
            w.Files.Put("build.json",Json(header,new BuildPart("file","SecretoBuild.dll",1000))),Ct);
        await w.Services.GetRequiredService<PerformanceSessions>().ImportAsync(w.Project,
            w.Files.Put("frame.json",Json(PerformanceTests.Header,PerformanceTests.Packet(0,100,_=>20000))),Ct);
        var run=Assert.Single(await w.Signal(AutomationEvent.BuildFinished,capture:capture.Id));
        Assert.True(run.State==RuleState.Completed,Exchange.Pack(run));
        string html=await File.ReadAllTextAsync(run.Actions[0].Output,Ct);
        Assert.Contains("FPS",html);
        Assert.Contains("50",html);
        Assert.Contains("Storage",html);
        Assert.DoesNotContain("Secreto",html);
        Assert.DoesNotContain(w.Project.Name,html);
        Assert.DoesNotContain("Harbor",html);
        Assert.True(w.Catalog.Get(w.Id)!.FileCount>0);
    }

    [Fact]
    public async Task CatalogSnapshotsComparisonAndRecoveryCopiesUseTheExistingServices()
    {
        using var w=new Workspace(Rule(AutomationEvent.Manual,new(AutoAction.Tag,"Build Review"),new(AutoAction.Scan),
            new(AutoAction.Snapshot),new(AutoAction.Compare),new(AutoAction.Dependencies),new(AutoAction.Backup),
            new(AutoAction.Diagnose),new(AutoAction.Recommend)),Rule(AutomationEvent.BackupFinished,new RuleStep(AutoAction.Review)));
        var runs=await w.Signal(AutomationEvent.Manual);
        Assert.True(runs[0].State==RuleState.Completed,Exchange.Pack(runs[0]));
        Assert.Equal(AutomationEvent.BackupFinished,runs[1].Event);
        Assert.Single(w.Store.Snapshots(w.Id,Ct));
        Assert.Equal("Build Review",w.Catalog.Get(w.Id)!.Tags);
        var backup=Assert.Single(runs[0].Actions,a=>a.Step.Action==AutoAction.Backup);
        Assert.True(File.Exists(backup.Output));
        var restored=await w.Services.GetRequiredService<Atlas.Backups.BackupService>().VerifyAsync(backup.Result,Ct);
        Assert.Equal("verified",restored.Status);
        var request=Assert.Single(w.Store.Requests(w.Id,Ct),r=>r.Action==AutoAction.Review);
        w.Store.Acknowledge(request);
        Assert.DoesNotContain(w.Store.Requests(w.Id,Ct),r=>r.Id==request.Id);
        var journal=w.Services.GetRequiredService<EngineeringReports>();
        var records=w.Store.Runs(w.Id,Ct);
        foreach(var type in Enum.GetValues<EngineeringFormat>())
        {
            var output=await journal.WriteAsync(w.Files.Destination,type,
                ()=>EngineeringBook.Automations(new(true),records,id=>w.Store.RunDetail(w.Id,id)),Ct);
            string text=await File.ReadAllTextAsync(output,Ct);
            Assert.DoesNotContain("privada",text);
            Assert.DoesNotContain("Build Review",text);
            Assert.DoesNotContain("Wave.cs",text);
            Assert.DoesNotContain(backup.Result,text);
        }
    }

    [Fact]
    public async Task MissingDestinationOrArchivedProjectCannotCreateAReportOrBackup()
    {
        using var w=new Workspace(Rule(AutomationEvent.Manual,new RuleStep(AutoAction.Backup)));
        Directory.Delete(w.Files.Destination);
        var skipped=Assert.Single(await w.Signal(AutomationEvent.Manual));
        Assert.Equal(RuleState.Skipped,skipped.State);
        Assert.Equal("automationOutput",skipped.Reason);
        Directory.CreateDirectory(w.Files.Destination);
        w.Catalog.Organize(w.Id,false,"",true);
        var archived=Assert.Single(await w.Signal(AutomationEvent.Manual));
        Assert.Equal(RuleState.Skipped,archived.State);
        Assert.Equal("projectMismatch",archived.Reason);
        Assert.Empty(Directory.GetFileSystemEntries(w.Files.Destination));
    }
}
