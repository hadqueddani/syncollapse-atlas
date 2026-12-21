using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Desktop;

internal static partial class InstallationCheck
{
    // Keep this probe independent of the editor, an account and any developer tools.
    // Every write is under the disposable root created for --verify-installation.
    static async Task<object> VerifyAdvancedAsync(IServiceProvider services,EngineeringWorkspace hub,Project project,
        string output,CancellationToken ct)
    {
        const string folder="Assets/Harbor/";
        const string model=folder+"Markers/Breakwater.obj",route=folder+"Resources/Signal/Route0.json";
        const string script=folder+"Scripts/MarkerRun.cs",prefab=folder+"Resources/Signal/Marker.prefab";
        string extra=SafeFileSystem.Root(SafeFileSystem.Child(AppContext.BaseDirectory,"Extras"));
        var sessions=hub.Store.History(project.Id,EvidenceKind.Performance);
        if(sessions.Count!=4)throw new MediaException("recordings");
        var player=sessions.Single(s=>s.Header.Origin=="DevelopmentPlayer" && s.Header.Device?.Scene=="Marker Run");
        var stream=await services.GetRequiredService<PerformanceSessions>().LoadAsync(player,ct);
        var measured=PerformanceStatistics.Measure(stream,FrameSpan.All(stream),new(),ct);
        if(stream.Count!=1725 || player.Header.Synthetic || measured.P95 is not >0 ||
            !stream.Events.Any(e=>e.Type==PerformanceEventType.Asset && e.Path==route))
            throw new MediaException("timeline");

        var graph=await services.GetRequiredService<AssetIntelligence>().AnalyzeAsync(project,new(),ct);
        bool observed=graph.Observations.Any(e=>e.Asset.Path==route && e.Capture.Id==player.Id);
        if(!observed || graph.Find(script)?.Outgoing.Any(e=>e.Target.Path==prefab && e.Evidence.Signal==UsageSignal.Load)!=true)
            throw new MediaException("intelligence");

        var before=new VersionSource(VersionOrigin.Directory,SafeFileSystem.Child(extra,"Signal Harbor 1.2"));
        var diff=await services.GetRequiredService<ProjectDiff>().CompareAsync(project,before,new(),null,ct,
            settings:new(VerifyAll:true));
        var scene=diff.Changes.Single(x=>x.Path==folder+"Scenes/Signal Harbor.unity");
        var versions=services.GetRequiredService<ProjectVersions>();
        var a=await versions.TextAsync(diff.A,scene.From,ct);
        var b=await versions.TextAsync(diff.B,scene.To,ct);
        bool light=a.Text!=null && b.Text!=null &&
            UnitySemanticDiff.Compare(scene.Path,a.Text,b.Text,ct).Properties.Any(p=>
                p.Kind==PropertyKind.Light && p.Before=="0.84" && p.After=="0.88");
        if(scene.Match!=IdentityMatch.Guid || !light)
            throw new MediaException("diff");

        var rules=AutomationDocument.Import(SafeFileSystem.Child(extra,"Signal Harbor/Atlas Rules/Harbor.en.json"),ct);
        var rule=rules.Single(r=>r.When==AutomationEvent.Imported);
        var signal=AutomationSignal.For(project.Id,rule.When,new AutomationFacts(model),
            new AutomationFacts(folder+"Markers/Nearshore.obj"));
        var simulation=(await services.GetRequiredService<AutomationEngine>()
            .DispatchAsync(new(project,new()),signal,ct,simulate:true,draft:rule)).Single();
        var reviewed=simulation.Actions.Where(action=>action.Step.Action==AutoAction.Review)
            .SelectMany(action=>action.Paths).ToArray();
        if(rules.Length!=4 || rules.Any(r=>r.Enabled) || simulation.State!=RuleState.Simulated ||
            simulation.Decisions.Length!=2 || simulation.Decisions.Any(d=>d.Result!=
                (d.Path==model?Decision.Matched:Decision.NotMatched)) ||
            !reviewed.SequenceEqual([model]))
            throw new MediaException("automation");

        var geometry=services.GetRequiredService<GeometryEngine>();
        var source=await geometry.InspectAsync(SafeFileSystem.Child(project.Root,model),ct);
        var export=await services.GetRequiredService<MeshExporter>().ExportAsync(source,MeshRecipe.For(GeometryPreset.Mobile),
            SafeFileSystem.Child(output,"Breakwater"),ct);
        var level=export.Levels.Single();
        var saved=await geometry.InspectAsync(SafeFileSystem.Child(export.Directory,level.Name),ct);
        if(source.Asset.TriangleCount!=36248 || level.Triangles<=0 || level.Triangles>=source.Asset.TriangleCount ||
            saved.Asset.TriangleCount!=level.Triangles || saved.Asset.MissingTextures)
            throw new MediaException("geometry");
        return new {recordings=sessions.Count,frames=stream.Count,p95=measured.P95,links=graph.Links,observed,
            changes=diff.Changes.Length,light,disabledRules=rules.Count(r=>!r.Enabled),reviewed=reviewed.Length,
            triangles=source.Asset.TriangleCount,reimported=saved.Asset.TriangleCount};
    }
}
