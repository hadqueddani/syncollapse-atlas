using Atlas.Backups;
using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.ProjectDiffTests;

namespace Atlas.Tests;

public sealed class AnalysisStorageTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;

    [Fact]
    public void LocalBudgetsBoundPartialRunsAndExpireWithoutCrossingDomains()
    {
        using var lab=new Lab();
        var store=lab.Store;
        Assert.Equal(new AnalysisStorage(),store.LoadStorage());
        store.SaveStorage(new(1,1,-1,300));
        Assert.Equal(new AnalysisStorage(1,1,0,168),new EngineeringStore(lab.Home).LoadStorage());
        var key=lab.Project.Id;
        void Fill(string domain,int seed,bool finish)
        {
            using var cache=new DerivedCache(store,key,domain);
            string data=new('X',1400);
            for(int i=0;i<2500;i++)cache.Put($"item-{seed}-{i}","s",data);
            if(finish)cache.Complete();
        }
        long Size(string kind)
        {
            using var db=store.Open();
            using var q=db.Query("""
                SELECT coalesce(sum(length(cast(payload as blob))+length(cast(path as blob))+length(stamp)),0)
                FROM derived WHERE project=$p AND kind=$k
                """,null,("$p",key),("$k",kind));
            return (long)q.ExecuteScalar()!;
        }
        Fill("other",0,true);
        var retained=Size("other");
        Assert.InRange(retained,1,Units.MiB);
        for(int i=0;i<6;i++)
        {
            Fill("model",i,false);
            Assert.InRange(Size("model"),1,2*Units.MiB);
        }
        Fill("model",6,true);
        Assert.InRange(Size("model"),1,Units.MiB);
        using(var db=store.Open())db.Execute("UPDATE derived SET utc=$u WHERE kind='model'",null,("$u",DateTime.UtcNow.AddDays(-3).Ticks));
        using(var cache=new DerivedCache(store,key,"model"))
        {
            Assert.False(cache.Get<string>("item-6-700","s",out _));
            cache.Complete();
        }
        Assert.Equal(0,Size("model"));
        Assert.Equal(retained,Size("other"));
        store.SaveStorage(new(0));
        using(var cache=new DerivedCache(store,key,"other"))
        {
            Assert.False(cache.Get<string>("item-0-0","s",out _));
            cache.Put("one","s","A");cache.Complete();
        }
        Assert.Equal(0,Size("other"));
    }

    [Fact]
    public async Task DisablingReuseKeepsSnapshotsAndWorkingTreeIntact()
    {
        using var lab=new Lab();
        var versions=Versions(lab);
        var file=lab.F.Put("Assets/note.txt","harbor");
        var saved=await versions.CaptureAsync(lab.Project,"Before",new(),null,Ct);
        var reindex=await versions.ReadAsync(lab.Project,new(),null,Ct);
        Assert.Equal(saved.Stamp.Count,reindex.Reused);
        lab.Store.SaveStorage(new(0));
        var full=await versions.ReadAsync(lab.Project,new(),null,Ct);
        Assert.Equal(0,full.Reused);
        Assert.Equal(saved.Stamp.Count,full.Files.Count);
        Assert.Equal("harbor",File.ReadAllText(file));
        Assert.Equal(saved.Source,Assert.Single(lab.Store.Snapshots(lab.Project.Id,Ct)).Source);
        Assert.Equal(saved.Stamp.Count,(await versions.ReadAsync(lab.Project,saved.Source,null,Ct)).Files.Count);
        lab.Store.SaveStorage(new());
        Assert.Equal(0,(await versions.ReadAsync(lab.Project,new(),null,Ct)).Reused);
    }

    [Fact]
    public async Task ComparisonLimitsCheckBothSidesAndReclaimOnlyAbandonedPrivateCopies()
    {
        using var lab=new Lab();
        const string file="Assets/Tide.png";
        var backups=new BackupService(lab.Catalog,lab.Catalog,lab.Home);
        async Task<VersionSource> Save(byte value)
        {
            // Deliberately uncompressed opaque bytes. Test only the private staging operation.
            var bytes=new byte[600*1024];
            bytes[0]=value;
            await File.WriteAllBytesAsync(lab.F.Put(file,""),bytes,Ct);
            return new(VersionOrigin.Backup,(await backups.CreateAsync(lab.Project,lab.F.Destination,new(),Ct)).Key);
        }
        var versions=Versions(lab);
        var a=await versions.ReadAsync(lab.Project,await Save(1),null,Ct);
        var b=await versions.ReadAsync(lab.Project,await Save(2),null,Ct);
        string root=Path.Combine(lab.Home.Home,"DiffPreviews");
        string Stub(bool expired,bool unknown)
        {
            string folder=Directory.CreateDirectory(Path.Combine(root,Guid.NewGuid().ToString("N"))).FullName;
            string flag=Path.Combine(folder,".lease");
            File.WriteAllText(flag,"");
            if(expired)File.SetLastWriteTimeUtc(flag,DateTime.UtcNow.AddHours(-3));
            File.WriteAllBytes(Path.Combine(folder,unknown?"keep.png":Guid.NewGuid().ToString("N")+".png"),[1]);
            return folder;
        }
        string old=Stub(true,false),recent=Stub(false,false),unknown=Stub(true,true),locked=Stub(true,false);
        using var opened=new FileStream(Path.Combine(locked,".lease"),FileMode.Open,FileAccess.Read,FileShare.None);
        string copy;
        using(var temp=new ComparisonFiles(lab.Home,new(lab.Home),new(ReserveMiB:16),new(ComparisonMiB:1,AbandonedHours:1)))
        {
            copy=await temp.Open(a,a.Find(file)!,Ct);
            Assert.True(File.Exists(copy));
            var problem=await Assert.ThrowsAsync<EngineeringException>(()=>temp.Open(b,b.Find(file)!,Ct));
            Assert.Equal("previewSpace",problem.Code);
            Assert.False(Directory.Exists(old));
            Assert.All(new[]{recent,unknown,locked},x=>Assert.True(Directory.Exists(x)));
        }
        Assert.False(File.Exists(copy));
        Assert.Equal(2,File.ReadAllBytes(Path.Combine(lab.F.Project,file))[0]);
        Assert.Equal(600*1024,(await versions.ReadAsync(lab.Project,a.Source,null,Ct)).Find(file)!.Bytes);
    }
}

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task AnalysisStorageSettingsPersistWithoutAProject()
    {
        using var f=new Fixture();
        var state=new LocalState(f.State);
        using var provider=App.BuildServices(state,new TestInteraction());
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.NavigateAsync(Area.Settings);
            var view=shell.Section<SettingsModel>();
            view.Language=1;
            view.CacheDays=7;view.CacheSize=16;view.ComparisonSize=0;view.ExpireHours=8;
            await view.SaveCommand.ExecuteAsync(null);
            Assert.Equal(new AnalysisStorage(16,7,0,8),new EngineeringStore(state).LoadStorage());
            await shell.NavigateAsync(Area.Overview);
            await shell.NavigateAsync(Area.Settings);
            Assert.Equal(7,view.CacheDays);
            Assert.Equal(0,view.ComparisonSize);
            Assert.Equal("Almacenamiento de análisis",view.AnalysisTitle);
            window.UpdateLayout();
            var editors=window.FindControl<ContentControl>("PageView")!.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
            Assert.Contains(editors,x=>x.Value==16 && x.Maximum==2048);
            editors.First(x=>x.Maximum==168).BringIntoView();
            window.UpdateLayout();
            shell.DismissCommand.Execute(null);
            var scroll=editors.First(x=>x.Maximum==168).GetVisualAncestors().OfType<ScrollViewer>()
                .Single(s=>s.Name=="SettingsScroll");
            scroll.Offset=new(0,Math.Max(0,scroll.Offset.Y+170));
            Capture(window,"Eng-storage-options");
        }
        finally{window.Close();}
    }
}
