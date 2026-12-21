using Atlas.Backups;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.AssetIntelligenceTests;

namespace Atlas.Tests;

public sealed class ProjectDiffTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal static ProjectVersions Versions(Lab lab)=>new(lab.Store,new(lab.Catalog,lab.Catalog,lab.Home));

    [Fact]
    public async Task GuidTokenBoundariesArePreservedAcrossBufferReads()
    {
        using var lab=new Lab();
        var a=new string('a',32);
        var b=new string('b',32);
        lab.F.Put("Assets/Scene.unity",new string(' ',128*1024-15)+"guid: "+a+"}\nnotguid: "+b+"\nguid: "+b+"0");
        var tree=await Versions(lab).ReadAsync(lab.Project,new(),null,Ct);
        Assert.Equal([a],tree.Find("Assets/Scene.unity")!.Links);
    }

    [Fact]
    public async Task SnapshotReuseRetentionAtomicRemovalMoveByGuidAndDependencyImpact()
    {
        using var lab=new Lab();
        var v=Versions(lab);
        var a=Asset(lab,"Wood.mat",3,Yaml(11));
        var b=Asset(lab,"Boat.prefab",4,Yaml(3));
        var c=Asset(lab,"Harbor.unity",5,Yaml(4));
        Asset(lab,"Light.png",11);
        Asset(lab,"Bright.png",12);
        var first=await v.CaptureAsync(lab.Project,"Before",new(),null,Ct);
        Assert.Equal(0,first.Reused);
        var same=await v.CaptureAsync(lab.Project,"Same",new(),null,Ct);
        Assert.Equal(0,same.AddedEntries);
        Assert.Equal(first.Stamp.Count,lab.Store.SnapshotUsage(lab.Project.Id).UniqueEntries);
        Assert.Empty((await new ProjectDiff(v).CompareAsync(lab.Project,first.Source,same.Source,null,Ct)).Changes);
        File.Delete(Path.Combine(lab.Project.Root,a));File.Delete(Path.Combine(lab.Project.Root,a+".meta"));
        var next=Asset(lab,"Pier/Flag.mat",3,Yaml(12)+"  flag: 5");
        var second=await v.CaptureAsync(lab.Project,"After",new(),null,Ct);
        Assert.Equal(2,second.AddedEntries);
        var comparison=await new ProjectDiff(v).CompareAsync(lab.Project,first.Source,second.Source,null,Ct);
        var change=Assert.Single(comparison.Changes,x=>x.From?.Path==a);
        Assert.Equal(next,change.To!.Path);
        Assert.Equal(IdentityMatch.Guid,change.Match);
        Assert.True(change.Flags.HasFlag(FileDelta.Edited|FileDelta.Moved|FileDelta.Renamed|FileDelta.Dependencies));
        Assert.Equal(11.ToString("x32"),Assert.Single(change.LostLinks));
        Assert.Equal(12.ToString("x32"),Assert.Single(change.NewLinks));
        Assert.Equal(2,comparison.Affected);
        Assert.Equal([b,c],comparison.Impact(change,Ct));
        Assert.False(comparison.A.HasContent);
        Assert.Equal("metadataOnly",(await Assert.ThrowsAsync<EngineeringException>(()=>v.TextAsync(comparison.A,change.From,Ct))).Code);
        var err=await Assert.ThrowsAsync<EngineeringException>(()=>v.CaptureAsync(lab.Project,"Overflow",new(3),null,Ct));
        Assert.Equal("snapshotFull",err.Code);
        Assert.Equal(3,lab.Store.Snapshots(lab.Project.Id,Ct).Length);
        await Assert.ThrowsAsync<EngineeringException>(()=>lab.Store.RemoveSnapshotsAsync(lab.Project.Id,[same],false,Ct));
        await lab.Store.RemoveSnapshotsAsync(lab.Project.Id,[first,same],true,Ct);
        Assert.Equal(second.Stamp.Count,lab.Store.SnapshotUsage(lab.Project.Id).UniqueEntries);
        var snapshot=await v.ReadAsync(lab.Project,second.Source,null,Ct);
        Assert.Equal(3.ToString("x32"),snapshot.AssetGuid(next));
        Assert.Equal(second.Id,Assert.Single(lab.Store.Snapshots(lab.Project.Id,Ct)).Id);
    }

    [Fact]
    public async Task DirectoryHintsStayIsolatedAndPreserveEveryFieldAcrossBatches()
    {
        using var lab=new Lab();
        using var other=new Fixture().Unity();
        const string scene="Assets/Plan.unity";
        var versions=Versions(lab);
        for(int i=0;i<205;i++)Asset(lab,$"Data/Tile{i}.asset",1000+i,Yaml(i+1));
        Asset(lab,"Plan.unity",8,Yaml(11));
        other.Put(scene,Yaml(13));
        lab.F.Put("Assets/Player.bin","binary\0payload");
        lab.F.Put("Assets/Remote.psd","version https://git-lfs.github.com/spec/v1\noid sha256:"+new string('0',64)+"\nsize 12\n");
        lab.F.Put("Packages/manifest.json","""{"dependencies":{"com.unity.render-pipelines.universal":"17.3.0"}}""");
        var a=new VersionSource(VersionOrigin.Directory,lab.Project.Root);
        var b=new VersionSource(VersionOrigin.Directory,other.Project);
        var original=await versions.ReadAsync(lab.Project,a,null,Ct);
        var secondary=await versions.ReadAsync(lab.Project,b,null,Ct);
        var cached=await versions.ReadAsync(lab.Project,a,null,Ct);
        Assert.Equal(original.Stamp.Count,cached.Reused);
        Assert.Equal(secondary.Stamp.Count,(await versions.ReadAsync(lab.Project,b,null,Ct)).Reused);
        Assert.NotEqual(original.Find(scene)!.Hash,secondary.Find(scene)!.Hash);
        foreach(var file in original.Files.Values)
            Assert.Equal(Exchange.Pack(file),Exchange.Pack(cached.Find(file.Path)));
        var location=Path.Combine(lab.Project.Root,scene);
        var time=File.GetLastWriteTimeUtc(location);
        lab.F.Put(scene,Yaml(88));
        File.SetLastWriteTimeUtc(location,time);
        var checkedAgain=await versions.ReadAsync(lab.Project,a,null,Ct,settings:new(VerifyAll:true));
        Assert.Equal(0,checkedAgain.Reused);
        Assert.Equal(88.ToString("x32"),checkedAgain.Find(scene)!.Links.Single());
        var updated=await versions.ReadAsync(lab.Project,a,null,Ct);
        Assert.Equal(checkedAgain.Find(scene)!.Hash,updated.Find(scene)!.Hash);
    }

    [Fact]
    public async Task LockedSourceFailsSnapshotWithoutPartialPublicationOrLeakingWorkerHandles()
    {
        using var lab=new Lab();
        var versions=Versions(lab);
        var path=lab.F.Put("Assets/Locked.cs","class Locked {}");
        for(int i=0;i<50;i++)lab.F.Put($"Assets/L{i}.cs",$"class L{i} {{}}");
        using(var pending=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            await Assert.ThrowsAnyAsync<IOException>(()=>versions.CaptureAsync(lab.Project,"Incomplete",new(),null,Ct));
        Assert.Empty(lab.Store.Snapshots(lab.Project.Id,Ct));
        var complete=await versions.CaptureAsync(lab.Project,"Reopened",new(),null,Ct);
        Assert.True(complete.AddedEntries>=51);
        using var handle=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        Assert.True(handle.CanRead);
    }

    [Fact]
    public async Task TwoDirectoriesDetectMetadataAndVersionChangesAndValidateAtPreview()
    {
        using var lab=new Lab();
        using var other=new Fixture().Unity();
        var v=Versions(lab);
        var p=lab.Project;
        string path=Asset(lab,"Signal.png",123,"content");
        other.Put(path,"content");
        other.Put(path+".meta","guid: 15a60b1637694b018a8baf265a9e34b5\n");
        other.Put("ProjectSettings/ProjectVersion.txt","m_EditorVersion: 6000.4.0f1\n");
        other.Put("Packages/manifest.json","""{"dependencies":{"com.unity.render-pipelines.high-definition":"17.1.0"}}""");
        other.Put("ProjectSettings/GraphicsSettings.asset","  m_CustomRenderPipeline: {fileID: 11400000}\n");
        other.Put("Assets/Test.bytes","\0\0binary");
        lab.F.Put("Temp/secret","absent");
        lab.F.Put("Assets/File.txt","same");
        other.Put("Assets/FileNew.txt","same");
        lab.F.Put("a/Unique.cs","foo");
        other.Put("b/Unique.cs","bar");
        var compare=await new ProjectDiff(v).CompareAsync(p,new(VersionOrigin.Directory,p.Root),new(VersionOrigin.Directory,other.Project),null,Ct);
        Assert.True(compare.UnityChanged && compare.PipelineChanged);
        Assert.Equal("HDRP (inferred)",compare.B.Stamp.Pipeline);
        Assert.Contains(compare.Changes,x=>x.Path==path && x.Flags.HasFlag(FileDelta.Importer|FileDelta.Guid));
        Assert.Contains(compare.Changes,x=>x.Flags.HasFlag(FileDelta.Package));
        Assert.DoesNotContain(compare.Changes,x=>x.Path=="Temp/secret");
        Assert.Contains(compare.Changes,x=>x.Match==IdentityMatch.Content && x.Path=="Assets/FileNew.txt");
        Assert.Contains(compare.Changes,x=>x.Match==IdentityMatch.Name && x.Confidence==Confidence.Uncertain);
        Assert.True((await v.TextAsync(compare.B,compare.B.Find("Assets/Test.bytes"),Ct)).Binary);
        var item=compare.B.Find(path);
        Assert.Equal("content",(await v.TextAsync(compare.B,item,Ct)).Text);
        var changed=other.Put(path,"changed");
        File.SetLastWriteTimeUtc(changed,new DateTime(item!.Modified,DateTimeKind.Utc));
        await Assert.ThrowsAsync<EngineeringException>(()=>v.TextAsync(compare.B,item,Ct));
    }

    [Fact]
    public async Task BackupPairAndWorkspaceShowOneTrueDifferenceWithoutExtraction()
    {
        using var lab=new Lab();
        var source=lab.Project;
        var backups=new BackupService(lab.Catalog,lab.Catalog,lab.Home);
        var versions=Versions(lab);var diff=new ProjectDiff(versions);
        var first=await backups.CreateAsync(source,lab.F.Destination,new(),Ct);
        string path="Assets/Wave.cs";
        lab.F.Put(path,"class Wave { int x; }");
        var second=await backups.CreateAsync(source,lab.F.Destination,new(Incremental:true),Ct);
        var left=new VersionSource(VersionOrigin.Backup,first.Key);
        var right=new VersionSource(VersionOrigin.Backup,second.Key);
        var pair=await diff.CompareAsync(source,left,right,null,Ct);
        var change=Assert.Single(pair.Changes);
        Assert.Equal(path,change.Path);
        Assert.Equal("class Wave {}",(await versions.TextAsync(pair.A,change.From,Ct)).Text);
        Assert.Equal("class Wave { int x; }",(await versions.TextAsync(pair.B,change.To,Ct)).Text);
        var live=await diff.CompareAsync(source,right,new(),null,Ct);
        Assert.Empty(live.Changes);
        Assert.Empty(Directory.GetDirectories(lab.F.Destination));
        Assert.Equal(second.Key,(await versions.CaptureAsync(source,"With backup",new(),null,Ct,backup:second.Key)).Stamp.Backup);
    }

    [Fact]
    public async Task TwoBranchesTwoCommitsAndWorkingTreeRemainIndependent()
    {
        using var lab=new GitLab();
        var session=await lab.InitAsync();
        var (db,p,backups)=BackupTests.Setup(lab.Fixture);
        var versions=new ProjectVersions(new(new(lab.Fixture.State)),backups);
        var diff=new ProjectDiff(versions);
        await lab.Git(lab.Root,"branch","baseline");
        string path="Assets/Wave.cs";
        lab.Fixture.Put(path,"class Wave { int angle; }");
        await lab.Git(lab.Root,"commit","-am","asset delta");
        lab.Fixture.Put(path,"class Wave { int pending; }");
        VersionSource Git(string rev)=>new(VersionOrigin.Git,rev);
        var branch=await diff.CompareAsync(p,Git("baseline"),Git("main"),session,Ct);
        var entry=Assert.Single(branch.Changes);
        Assert.Equal("class Wave { int angle; }",(await versions.TextAsync(branch.B,entry.To,Ct)).Text);
        var commits=await diff.CompareAsync(p,Git(branch.A.Stamp.Commit),Git(branch.B.Stamp.Commit),session,Ct);
        Assert.Equal(entry.Path,Assert.Single(commits.Changes).Path);
        var live=await diff.CompareAsync(p,Git("HEAD"),new(),session,Ct);
        Assert.Equal("class Wave { int pending; }",(await versions.TextAsync(live.B,Assert.Single(live.Changes).To,Ct)).Text);
        Assert.Equal("main",await lab.Git(lab.Root,"branch","--show-current"));
        Assert.Single((await session.StatusAsync(Ct)).Changes);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>versions.CaptureAsync(p,"Never",new(),session,new(true)));
        Assert.NotNull(db.Get(p.Id));
    }
}
