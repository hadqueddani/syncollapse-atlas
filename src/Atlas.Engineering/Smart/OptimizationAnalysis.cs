using System.Security.Cryptography;
using System.Text;
using Atlas.Analytics;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Atlas.VersionControl;

namespace Atlas.Engineering;

public static class GitPreflight
{
    public static async Task<GitEvidence> ReadAsync(Project project,GitSession? session,CancellationToken ct)
    {
        string? root=ProjectProbe.RepositoryRoot(SafeFileSystem.Root(project.Root));
        if (root==null) return new("none");
        // Never choose another executable or grant trust to a newly discovered parent repository.
        if (session==null || !RelativePath.Comparer.Equals(project.Root,session.Root) ||
            !RelativePath.Comparer.Equals(root,session.Repository))return new("untrusted");
        var status=await session.StatusAsync(ct).ConfigureAwait(false);
        return new(status.Conflict?"conflict":status.Clean?"clean":"dirty",status.Changes.Count,status.Head,
            Digest(Exchange.Pack(new {session.Repository,session.Executable,status})),status.Changes.Select(c=>c.Path).ToArray());
    }

    internal static string Digest(string raw) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}

public sealed record AnalysisRequest(OptimizationProfile Profile, PlatformProfile Device, BuildBudget Limits,
    Capture? Inventory=null, Capture? Build=null,Capture? Previous=null,Capture? Session=null,
    string[]? Excluded=null,string[]? Ignored=null,[property:System.Text.Json.Serialization.JsonIgnore] GitSession? Git=null,Capture? Layout=null,
    Capture? Performance=null,FrameBudget? Frames=null,UsageOptions? Usage=null);

public sealed partial class OptimizationAnalysis(AtlasDatabase db,EngineeringStore store,MemoryAnalysis memory,MemoryImporter importer,
    DiagnosticService diagnostics, BuildAnalysis builds,GeometryEvidence? geometry=null)
{
    public string Revision(Project p) => GitPreflight.Digest(Exchange.Pack(new
    {
        p.Id,p.Root,p.ScannedUtc,p.Info.Version,Editor=db.Export(p.Id)?.Utc,
        Latest=Enum.GetValues<EvidenceKind>().Select(f=>store.History(p.Id,f,1).FirstOrDefault()?.Id).ToArray()
    }));

    public Task<AnalysisBatch> RunAsync(Project project,Preferences settings,AnalysisRequest request,CancellationToken ct,
        IProgress<WorkProgress>? progress=null,MemoryResult? cached=null) => Task.Run(async () =>
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(db.Get(project.Id)==project && project.ScannedUtc>0,"stale");
        request.Limits.Validate();
        var device=request.Device;
        var policy=request.Profile.Validate();
        Guard.Require(device.Target==policy.Platform,"profile");
        if(policy.CleanupOnly)request=request with {Inventory=null,Build=null,Previous=null,Session=null,Layout=null,Performance=null};
        bool synthetic=request.Inventory?.Header.Synthetic==true || request.Build?.Header.Synthetic==true ||
            request.Previous?.Header.Synthetic==true || request.Session?.Header.Synthetic==true || request.Layout?.Header.Synthetic==true ||
            request.Performance?.Header.Synthetic==true;
        var rules=new OptimizationRules(policy,device,request.Excluded,request.Ignored);
        var revision=Revision(project);
        var gate=new ProgressGate(progress);
        var git=await GitPreflight.ReadAsync(project,request.Git,ct);
        bool backup=db.HistoryOf(project.Id,["full","incremental"]).Any(o=>o.Status=="verified");
        if (!backup) rules.Add(Rule.BackupStatus,"Backups",[],"0",execution:Execution.Information,risk:Risk.Low);
        if (git.State is "dirty" or "conflict" or "untrusted")
            rules.Add(Rule.GitChanges,"Git",git.Paths??[],git.Count.ToString(),git.State,execution:Execution.Information,
                confidence:git.State=="untrusted"?EvidenceQuality.Insufficient:EvidenceQuality.Confirmed,risk:Risk.High,key:"git");
        var build=request.Build==null?null:await builds.LoadAsync(request.Build,ct);
        Guard.Require(build==null || build.Capture.Project==project.Id,"projectMismatch");
        if (build!=null && !policy.CleanupOnly)
        {
            Guard.Require(request.Previous==null || request.Previous.Project==project.Id,"projectMismatch");
            var previous=request.Previous==null?null:await builds.LoadAsync(request.Previous,ct);
            rules.InspectBuild(build,previous,request.Limits,ct);
        }
        BuildView? layout=null;
        if(request.Layout!=null && !policy.CleanupOnly && request.Layout.Id!=request.Build?.Id)
        {
            Guard.Require(request.Layout.Project==project.Id,"projectMismatch");
            layout=await builds.LoadAsync(request.Layout,ct);
            Guard.Require(layout.Scope==BuildScope.BundleLayout,"schema");
            rules.InspectBuild(layout,null,request.Limits,ct);
        }
        if (request.Session!=null && !policy.CleanupOnly)
        {
            Guard.Require(request.Session.Project==project.Id,"projectMismatch");
            var session=await importer.LoadAsync(request.Session,ct);
            if (session.SustainedGrowth)
                rules.Add(Rule.SessionGrowth,"Memory",[],$"{session.Samples.Length:N0} · {Units.Size(session.Used.Delta??0)}",
                    session.Capture.Header.Origin,execution:Execution.Information,confidence:EvidenceQuality.Low,risk:Risk.Unknown);
        }

        long? sourceBytes=null;
        AnalysisSources? sources=null;
        UsageGraph? usage=null;
        MemoryResult analysis;
        if(policy.CleanupOnly)
            analysis=new(project.Id,project.ScannedUtc,device,[],MemoryTotals.Of([]),0,0,0,null,null);
        else if (cached!=null && cached.Project==project.Id && cached.Scanned==project.ScannedUtc &&
            cached.Inventory==request.Inventory && cached.Build==request.Build && Exchange.Pack(cached.Platform)==Exchange.Pack(device))
            analysis=cached;
        else analysis=await memory.AnalyzeAsync(project,device,ct,progress,request.Inventory,build);
        if (!policy.CleanupOnly)
        {
            int done=0;
            foreach (var item in analysis.Items)
            {
                ct.ThrowIfCancellationRequested();
                rules.Inspect(item);
                gate.Report("rules",++done,analysis.Items.Length,item.Resource.Path);
            }
            foreach (var alert in analysis.BudgetAlerts())
                rules.Add(Rule.MemoryLimit,"Memory",[],alert=="ramBudget"?
                    $"{Units.Size(analysis.Totals.Cpu!.Value)} > {Units.Size(device.CpuBudget!.Value)}":
                    $"{Units.Size(analysis.Totals.Gpu!.Value)} > {Units.Size(device.GpuBudget!.Value)}",
                    execution:Execution.Information,risk:Risk.Low,key:alert,context:alert);
            usage=await new AssetIntelligence(db,store).AnalyzeAsync(project,request.Usage??new(),ct,progress,
                includePerformance:request.Performance?.Id);
            sources=await InspectSignals(usage,request,analysis,rules,ct,progress);
            sourceBytes=await ProjectEvidence(project,settings,build,layout,analysis,policy,rules,usage,ct,progress);
        }
        var cleanup=new Dictionary<string,IndexEntry>();
        foreach (var file in db.GeneratedFiles(project.Id,ct))
        {
            var rule=file.Path.StartsWith("Library/ShaderCache/",StringComparison.Ordinal)?Rule.ShaderCache:Rule.TemporaryFile;
            if (file.Bytes<=0 || !policy.Includes(rule) || !AssetRules.Cache(file.Path) ||
                file.Path.Contains("/.atlas-",StringComparison.OrdinalIgnoreCase) ||
                file.Path.Split('/').Any(x=>x.ToLowerInvariant() is ".git" or ".hg" or ".svn")) continue;
            cleanup[file.Path]=file;
            rules.Add(rule,"Storage",[file.Path],Units.Size(file.Bytes),RecoveryRules.TitleForOrigin(file.Path),
                new(ChangeAction.Quarantine),Execution.LocalReview,EvidenceQuality.Confirmed,Risk.Low,
                savings:new(Local:file.Bytes));
        }
        var items=rules.Results();
        bool reRank=false;
        if(usage!=null)AddReferences(project.Id,items,build,layout,usage,ct);
        var resources=analysis.Items.Select(x=>x.Resource).ToDictionary(x=>x.Key);
        int checkedFiles=0;
        for(int i=0;i<items.Length;i++)
        {
            var item=items[i];
            ct.ThrowIfCancellationRequested();
            if (item.Execution==Execution.EditorReview)
            {
                var r=resources[item.ObjectKey];
                var sidecar=db.FileAt(project.Id,r.Path+".meta")??throw new EngineeringException("stale");
                items[i]=item with { Signature=new(r.SourceBytes,r.Modified,r.SourceHash,r.Guid,r.MetaHash,sidecar.Bytes,r.MetaModified) };
            }
            if (item.Execution==Execution.LocalReview)
            {
                var file=cleanup[item.Path];
                try
                {
                    var signature=await Streams.HashAsync(SafeFileSystem.Child(project.Root,file.Path),ct);
                    SafeFileSystem.RequireUnchanged(project.Root,new(file.Path,file.Bytes,file.ModifiedUtc));
                    items[i]=item with {Signature=new(file.Bytes,file.ModifiedUtc,signature)};
                }
                catch (Exception e) when (SafeFileSystem.Recoverable(e))
                {
                    var locked=item with {Execution=Execution.Information,Context="unavailable",Savings=new(),Confidence=EvidenceQuality.Insufficient};
                    items[i]=locked with {Priority=Ranking.Score(locked,policy.Ranking)};
                    reRank=true;
                }
                gate.Report("hash",++checkedFiles,cleanup.Count,file.Path);
            }
        }
        Guard.Require(db.Get(project.Id)?.ScannedUtc==project.ScannedUtc && revision==Revision(project),"stale");
        if(reRank)items=Ranking.Sort(items,OrderMetric.Priority).ToArray();
        var batch=new AnalysisBatch(project.Id,project.ScannedUtc,Units.Now,policy,device,items,analysis,git,backup,
            build?.Capture.Id,request.Session?.Id,revision,
            new(sourceBytes,project.TotalBytes,build?.Header.OutputBytes,analysis.Totals.Cpu,analysis.Totals.Gpu),synthetic,sources);
        return batch;
    },ct);

    void AddReferences(long project,Advice[] items,BuildView? build,BuildView? layout,UsageGraph usage,CancellationToken ct)
    {
        const int maximum=256;
        var filter=items.Where(x=>x.Execution!=Execution.Information || x.Rule==Rule.NoReferences)
            .SelectMany(x=>x.Files).Where(AssetRules.IsAsset).ToHashSet(RelativePath.Comparer);
        if(filter.Count==0)return;
        Dictionary<string,HashSet<string>> index=new(RelativePath.Comparer);
        void Add(string target,string owner)
        {
            if(target==owner || !filter.Contains(target))return;
            if(!index.TryGetValue(target,out var paths))index[target]=paths=new(RelativePath.Comparer);
            if(paths.Count<=maximum)paths.Add(owner);
        }
        foreach(var (target,owner) in db.ReferencePaths(project,ct))Add(target,owner);
        foreach(var path in filter)
        {
            if(usage.Find(path) is not {} node)continue;
            foreach(var edge in node.Incoming)
            {
                ct.ThrowIfCancellationRequested();
                if(edge.Enabled && !edge.Source.External)Add(path,edge.Source.Path);
            }
        }
        foreach(var view in new[]{build,layout}.OfType<BuildView>())
        {
            foreach(var (owner,targets) in view.Dependencies.Concat(view.Layout.Members))
            {
                ct.ThrowIfCancellationRequested();
                foreach(var target in targets)Add(target,owner);
            }
        }
        for(int i=0;i<items.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var item=items[i];
            if(!item.Files.Any(index.ContainsKey))continue;
            var all=item.Dependencies.Concat(item.Files.Where(index.ContainsKey).SelectMany(f=>index[f]))
                .Distinct(RelativePath.Comparer).Take(maximum+1).ToArray();
            items[i]=item with {Dependencies=all.Take(maximum).Order(RelativePath.Comparer).ToArray(),MoreDependencies=all.Length>maximum};
        }
    }

    // A missing-link observation is informational only. It must not relax the stricter
    // candidate and quarantine gates or suppress evidence of historical/dynamic use.
    static bool NoKnownLinks(UsageNode node)=>node.State==UsageState.PotentiallyUnused ||
        node is {State:UsageState.UnresolvedUsage,Reason:UsageSignal.ReadGap,HasMeta:true,HasDynamic:false,
            EntryPoint:false,Reachable:false,Conditional:false,Incoming.Count:0} &&
        !node.Evidence.Any(x=>x.Signal is UsageSignal.Historical or UsageSignal.Dynamic);

    async Task<long> ProjectEvidence(Project project,Preferences settings,BuildView? build,BuildView? layout,MemoryResult mem,
        OptimizationProfile profile,OptimizationRules rules,UsageGraph usage,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        foreach (string topic in new[]{DiagnosticService.Problems,DiagnosticService.Duplicates})
            if (db.LastCheck(project.Id,topic)==0)
                await diagnostics.CheckAsync(project,settings,topic,ct,progress,true);
        foreach (var finding in db.ReadFindings(project.Id,DiagnosticService.Problems,ct))
        {
            if (finding.Code is "missingMeta" or "duplicateGuid" or "invalidMeta" or "gitLimit" or "noManifest" or
                "manifest" or "lfs" or "gitIgnore" or "unresolved" || finding.Severity==Severity.Error)
                rules.Add(Rule.Inconsistent,"Diagnostics",[finding.Path],finding.Code,confidence:
                    finding.Confidence==Confidence.Confirmed?EvidenceQuality.Confirmed:EvidenceQuality.Medium,risk:Risk.Unknown,
                    key:finding.Code+"|"+finding.Path);
        }
        var built=build?.Packed.Select(x=>x.Path).ToHashSet()??[];
        var bundled=mem.Items.Where(x=>!string.IsNullOrEmpty(x.Resource.Bundle)).Select(x=>x.Resource.Path).ToHashSet();
        foreach(var view in new[]{build,layout}.OfType<BuildView>())
        {
            built.UnionWith(view.Dependencies.Values.SelectMany(x=>x));
            bundled.UnionWith(view.Layout.Members.Values.SelectMany(x=>x));
        }
        long sourceBytes=0;
        var duplicateHashes=db.HashGroups(project.Id,ct).Select(f=>f.Detail).ToHashSet(StringComparer.Ordinal);
        var duplicates=new Dictionary<string,List<IndexEntry>>();
        foreach (var row in db.IndexedAssets(project.Id,ct))
        {
            var f=row.File;
            sourceBytes=checked(sourceBytes+f.Bytes);
            if (f.Hash is {Length:64} hash && duplicateHashes.Contains(hash))
            {
                if (!duplicates.TryGetValue(hash,out var copies)) duplicates[hash]=copies=[];
                copies.Add(f);
            }
            if (profile.IncludeOrphans && f.Kind is AssetKind.Audio or AssetKind.Texture or AssetKind.Model or AssetKind.Material or AssetKind.Prefab
                && usage.Find(f.Path) is {} node && NoKnownLinks(node)
                && !row.Referenced && !row.EditorReferenced && row.Guid!="" && !built.Contains(f.Path) && !bundled.Contains(f.Path)
                && !f.Path.Split('/').Any(s=>s.Equals("Resources",StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("StreamingAssets",StringComparison.OrdinalIgnoreCase) || s.Equals("Plugins",StringComparison.OrdinalIgnoreCase) ||
                    s.Contains("Addressable",StringComparison.OrdinalIgnoreCase)))
                rules.Add(Rule.NoReferences,"Dependencies",[f.Path],row.Guid,execution:Execution.Information,
                    confidence:node.State==UsageState.PotentiallyUnused?EvidenceQuality.Low:EvidenceQuality.Insufficient,
                    risk:Risk.Unknown,key:row.Guid,context:node.State==UsageState.PotentiallyUnused?null:"missingGraph");
        }
        foreach (var (hash,files) in duplicates)
        {
            if (files.Count<2) continue;
            var extra=files.Skip(1).Sum(x=>x.Bytes);
            rules.Add(files.All(x=>x.Kind==AssetKind.Audio)?Rule.DuplicateAudio:Rule.Duplicate,"Assets",
                files.Select(x=>x.Path).ToArray(),$"SHA-256 {hash}",confidence:EvidenceQuality.Confirmed,risk:Risk.High,
                cost:Effort.High,savings:new(Source:extra,Local:extra),key:hash);
        }
        return sourceBytes;
    }
}
