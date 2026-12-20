using Atlas.Backups;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class BackupTests
{
    public static (AtlasDatabase Db, Project P, BackupService Service) Setup(Fixture f)
    {
        var local=new LocalState(f.State);
        var db=new AtlasDatabase(local);
        var project=db.Register(new ProjectProbe().Inspect(f.Project));
        return (db,project,new BackupService(db,db,local));
    }

    sealed class Callback(Action<WorkProgress> callback):IProgress<WorkProgress>
    {
        public void Report(WorkProgress value)=>callback(value);
    }

    [Fact]
    public async Task RestoreBesidePackIsIsolatedAndCannotReplacePack()
    {
        using var f=new Fixture().Unity();
        var ct=TestContext.Current.CancellationToken;
        var (_,p,service)=Setup(f);
        var full=await service.CreateAsync(p,f.Destination,new(),ct);
        string digest=await Streams.HashAsync(full.Location,ct);
        var sibling=await service.RestoreAsync(full.Key,f.Destination,"Fresh copy",null,true,ct);
        Assert.True(File.Exists(Path.Combine(sibling.Location,"Assets","Wave.cs.meta")));
        await Assert.ThrowsAsync<IOException>(()=>service.RestoreAsync(full.Key,f.Destination,Path.GetFileName(full.Location),"Assets/Wave.cs",true,ct));
        Assert.Equal(digest,await Streams.HashAsync(full.Location,ct));
    }

    [Fact]
    public async Task FullIncrementalTracksChangesByContentAndRestoresByteForByte()
    {
        using var f=new Fixture().Unity();
        f.Put("Library/Cache.bytes","cache");
        f.Put("Logs/editor.txt","log");
        f.Put("Temp/empty.txt","");
        f.Put("Assets/Library/original","user data");
        f.Put(".git/config","local metadata");
        f.Put("Assets/Empty.asset","");
        var omit=f.Put("Assets/obsolete","old");
        var empty=Directory.CreateDirectory(Path.Combine(f.Project,"Assets","波","Vacío"));
        var audio=f.Put("Assets/音楽.wav","");
        var bytes=new byte[1024*1024+23];
        new Random(702).NextBytes(bytes);
        var ct=TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(audio,bytes,ct);
        var (db,p,service)=Setup(f);
        var full=await service.CreateAsync(p,f.Destination,new(),ct);
        Assert.Equal("verified",full.Status);
        Assert.Equal(9,full.Count);
        var browser=await service.BrowseAsync(full.Key,ct);
        Assert.Equal(full.Bytes,browser.Info.Bytes);
        Assert.Empty(browser.Info.RequiredPacks);
        Assert.Equal(0,browser.Info.Reused);
        Assert.Equal("Assets/Library/original",Assert.Single(browser.Files("Library",0,50,ct).Items).Path);
        Assert.Equal(".git/config",Assert.Single(browser.Files("config",0,50,ct).Items).Path);
        var script=Path.Combine(f.Project,"Assets","Wave.cs");
        var time=File.GetLastWriteTimeUtc(script);
        f.Put("Assets/Wave.cs","class Tide {}");
        File.SetLastWriteTimeUtc(script,time);
        f.Put("Assets/Harbor.wav","new");
        File.Delete(omit);
        var inc=await service.CreateAsync(p,f.Destination,new(true),ct);
        var delta=await service.BrowseAsync(inc.Key,ct);
        Assert.True(delta.Info.ArchiveBytes<browser.Info.ArchiveBytes/10);
        Assert.Equal(full.Key+".atlas",Assert.Single(delta.Info.RequiredPacks));
        Assert.Equal(7,delta.Info.Reused);
        Assert.DoesNotContain(delta.Files("",0,30,ct).Items,x=>x.Path.EndsWith("obsolete",StringComparison.Ordinal));
        Assert.False(Assert.Single(delta.Files("Wave.cs",0,1,ct).Items).Reused);
        var restored=await service.RestoreAsync(inc.Key,f.Home,"Restaurado 東京",null,true,ct);
        Assert.Equal("restored",restored.Status);
        Assert.Equal(restored.Bytes,inc.Bytes);
        Assert.Equal(inc.Count,restored.Count);
        Assert.True(Directory.Exists(Path.Combine(restored.Location,Path.GetRelativePath(f.Project,empty.FullName))));
        Assert.False(Directory.Exists(Path.Combine(restored.Location,"Library")));
        Assert.Equal("class Tide {}",await File.ReadAllTextAsync(Path.Combine(restored.Location,"Assets/Wave.cs"),ct));
        foreach(var file in delta.Files("",0,100,ct).Items)
        {
            var saved=SafeFileSystem.Child(restored.Location,file.Path);
            var input=SafeFileSystem.Child(f.Project,file.Path);
            Assert.Equal(await Streams.HashAsync(input,ct),await Streams.HashAsync(saved,ct));
            Assert.Equal(File.GetLastWriteTimeUtc(input),File.GetLastWriteTimeUtc(saved));
        }
        var single=await service.RestoreAsync(full.Key,f.Home,"old.cs","Assets/Wave.cs",true,ct);
        Assert.Equal("class Wave {}",await File.ReadAllTextAsync(single.Location,ct));
        await Assert.ThrowsAsync<IOException>(()=>service.RestoreAsync(inc.Key,f.Home,"old.cs","Assets/Wave.cs",true,ct));
        await Assert.ThrowsAsync<IOException>(()=>service.RestoreAsync(full.Key,f.Home,"Restaurado 東京",null,true,ct));
        Assert.Equal("class Wave {}",await File.ReadAllTextAsync(single.Location,ct));
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.RestoreAsync(full.Key,f.Project,"nested",null,true,ct));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.RestoreAsync(full.Key,f.Home,"declined",null,false,ct));
        Assert.False(Directory.Exists(Path.Combine(f.Home,"declined")));
        Assert.Equal(4,db.HistoryOf(p.Id).Count);
    }

    [Fact]
    public async Task VerifyDetectsDamageAndMissingBaseAndProtectsPublishedDirectories()
    {
        using var f=new Fixture().Unity();
        var ct=TestContext.Current.CancellationToken;
        var (db,p,service)=Setup(f);
        var full=await service.CreateAsync(p,f.Destination,new(),ct);
        var delta=await service.CreateAsync(p,f.Destination,new(true),ct);
        var copy=Path.Combine(f.Home,"safe-copy.atlas");
        File.Copy(full.Location,copy);
        using (var stream=File.OpenWrite(full.Location)) { stream.Position=ArchiveFormat.HeaderBytes; stream.WriteByte(0); }
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.RestoreAsync(delta.Key,f.Home,"unsafe",null,true,ct));
        Assert.False(Directory.Exists(Path.Combine(f.Home,"unsafe")));
        Assert.Equal("failed",Assert.Single(db.HistoryOf(p.Id,["restore"])).Status);
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.VerifyAsync(delta.Key,ct));
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.VerifyAsync(full.Key,ct));
        Assert.Equal("damaged",db.Operation(delta.Key)?.Status);
        File.Move(full.Location,full.Location+".bad");
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.VerifyAsync(delta.Key,ct));
        File.Copy(copy,full.Location);
        Assert.Equal("verified",(await service.VerifyAsync(delta.Key,ct)).Status);
    }

    [Fact]
    public async Task OpenExternalFullAndIncrementalWithoutCatalogOrSource()
    {
        using var f=new Fixture().Unity();
        var ct=TestContext.Current.CancellationToken;
        var (_,p,writer)=Setup(f);
        var full=await writer.CreateAsync(p,f.Destination,new(),ct);
        f.Put("Assets/Flag.cs","class Flag {}");
        var delta=await writer.CreateAsync(p,f.Destination,new(true),ct);
        Directory.Move(f.Project,f.Project+" offline");
        var local=new LocalState(Path.Combine(f.Home,"new state"));
        var store=new AtlasDatabase(local);
        var reader=new BackupService(store,store,local);
        Assert.Empty(store.Projects());
        var other=await reader.ImportAsync(delta.Location,ct);
        Assert.Equal(0,other.Project);
        var output=await reader.RestoreAsync(other.Key,f.Home,"Rebuilt",null,true,ct);
        Assert.True(new ProjectProbe().Inspect(output.Location).Complete);
        Assert.Equal("class Flag {}",await File.ReadAllTextAsync(Path.Combine(output.Location,"Assets/Flag.cs"),ct));
        Assert.Equal(2,store.HistoryOf(0).Count);
        Assert.Equal("verified",(await reader.ImportAsync(full.Location,ct)).Status);
    }

    [Fact]
    public async Task CancellationRecordsClosedFailureAndSealedPartialCanRecover()
    {
        using var f=new Fixture().Unity();
        var ct=TestContext.Current.CancellationToken;
        var (db,p,service)=Setup(f);
        f.Put("Assets/big.txt",new string('x',1024*1024+50));
        using var cancel=new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.CreateAsync(p,f.Destination,new(),cancel.Token,
            new Callback(progress=> {if (progress.Stage=="backup") cancel.Cancel();})));
        var early=Assert.Single(db.HistoryOf(p.Id));
        Assert.Equal("cancelled",early.Status);
        Assert.False(File.Exists(early.Location));
        Assert.True(File.Exists(early.Location+BackupService.Partial));
        using var seal=new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.CreateAsync(p,f.Destination,new(),seal.Token,
            new Callback(progress=> {if (progress.Stage=="verify") seal.Cancel();})));
        var late=db.HistoryOf(p.Id).First();
        Assert.Equal("cancelled",late.Status);
        Assert.False(File.Exists(late.Location));
        db.Record(late with {Status="verifying"});
        var restarted=new AtlasDatabase(new LocalState(f.State));
        Assert.Equal(1,restarted.RecoverInterrupted());
        Assert.Equal("interrupted",restarted.Operation(late.Key)?.Status);
        var recovered=await service.VerifyAsync(late.Key,ct);
        Assert.True(File.Exists(recovered.Location));
        Assert.Equal("verified",recovered.Status);
        using var restore=new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.RestoreAsync(late.Key,f.Home,"Restored",null,true,restore.Token,
            new Callback(progress=>restore.Cancel())));
        Assert.False(Directory.Exists(Path.Combine(f.Home,"Restored")));
        Assert.Equal("cancelled",Assert.Single(db.HistoryOf(p.Id,["restore"])).Status);
        Assert.Equal("restored",(await service.RestoreAsync(late.Key,f.Home,"Restored",null,true,ct)).Status);
    }

    [Fact]
    public async Task LocksConcurrentChangesMissingBaseAndSafeExclusions()
    {
        using var f=new Fixture().Unity();
        var ct=TestContext.Current.CancellationToken;
        var (db,p,service)=Setup(f);
        var locked=f.Put("Assets/Lock.bin","hold");
        var editor=f.Put("Temp/UnityLockfile","");
        f.Put("Library/a","cache");
        f.Put("obj","original file named obj");
        f.Put(".git/HEAD","fake");
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.CreateAsync(p,f.Project,new(),ct));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.CreateAsync(p,f.Destination,new(true),ct));
        using (File.Open(editor,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            await Assert.ThrowsAsync<IOException>(()=>service.CreateAsync(p,f.Destination,new(),ct));
        using (File.Open(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            await Assert.ThrowsAsync<IOException>(()=>service.CreateAsync(p,f.Destination,new(),ct));
        await Assert.ThrowsAsync<IOException>(()=>service.CreateAsync(p,f.Destination,new(),ct,
            new Callback(x=>{ if (x.Stage=="source") f.Put("Assets/Wave.cs","class Wave { int changedDuringBackup; }"); })));
        Assert.All(db.HistoryOf(p.Id),x=>Assert.Equal("failed",x.Status));
        var all=await service.CreateAsync(p,f.Destination,new(false,true,false),ct);
        var contents=(await service.BrowseAsync(all.Key,ct)).Files("",0,200,ct).Items;
        Assert.Contains(contents,x=>x.Path=="Library/a");
        var filtered=await service.CreateAsync(p,f.Destination,new(false,false,false),ct);
        var subset=(await service.BrowseAsync(filtered.Key,ct)).Files("",0,200,ct).Items;
        Assert.Contains(subset,x=>x.Path=="obj");
        Assert.DoesNotContain(subset,x=>x.Path=="Library/a");
        Assert.DoesNotContain(contents,x=>x.Path==".git/HEAD");
    }
}
