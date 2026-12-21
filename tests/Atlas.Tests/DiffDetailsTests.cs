using Atlas.Backups;
using Atlas.Engineering;
using Atlas.Optimizer;
using static Atlas.Tests.ProjectDiffTests;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public sealed class DiffDetailsTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static DiffDetails Details(Lab lab,ToolProcess tools)=>new(Versions(lab),new(tools),new(tools),lab.Home,
        new(lab.Home),new(lab.Home));

    [Fact]
    public async Task PixelChangesIncludeAlphaAndDifferentResolutionsNeverInventCoordinates()
    {
        var diff=DiffDetails.Difference(new([20,90,50,0,10,20,30,255],2,1),
            new([20,90,50,100,10,20,30,255],2,1),Ct);
        Assert.Equal(1,diff.Changed);
        Assert.Equal(12.5,diff.MeanDelta);
        Assert.Equal(new byte[]{100,100,100,255,0,0,0,255},diff.Image.Bgra);
        using var lab=new Lab();
        using var images=new MediaLab();
        var service=Details(lab,images.Runner);
        string file="Assets/Beach.png";
        var path=images.Png(file,w:256,h:198);
        File.Copy(path,lab.F.Put(file,""),true);
        images.Png(file,w:128,h:99);
        var pair=await new ProjectDiff(Versions(lab)).CompareAsync(lab.Project,new(),new(VersionOrigin.Directory,images.Fixture.Project),null,Ct);
        var delta=Assert.Single(pair.Changes,x=>x.Path==file);
        using var media=await service.MediaAsync(pair,delta,Capabilities.Native(),Ct);
        Assert.Equal(256,media.A.Width);
        var frames=await media.SeekAsync(0,Ct);
        Assert.Null(frames.Pixels);
        Assert.Equal(128,frames.B.Width);
        images.Fixture.Put(file,"corrupt");
        await Assert.ThrowsAnyAsync<IOException>(()=>media.SeekAsync(0,Ct));
    }

    [Fact]
    public async Task VerifiedBackupsUsePrivateTemporaryMediaAndReleaseItOnExit()
    {
        using var lab=new Lab();
        using var images=new MediaLab();
        var service=Details(lab,images.Runner);
        string file="Assets/Beach.png";
        var backups=new BackupService(lab.Catalog,lab.Catalog,lab.Home);
        async Task<VersionSource> Make(int seed)
        {
            File.Copy(images.Png(file,seed:seed),lab.F.Put(file,""),true);
            var backup=await backups.CreateAsync(lab.Project,lab.F.Destination,new(),Ct);
            return new(VersionOrigin.Backup,backup.Key);
        }
        var pair=await new ProjectDiff(Versions(lab)).CompareAsync(lab.Project,await Make(17),await Make(128),null,Ct);
        var delta=Assert.Single(pair.Changes);
        Assert.True(DiffDetails.CanCompareMedia(delta));
        using(var media=await service.MediaAsync(pair,delta,Capabilities.Native(),Ct))
        {
            var frames=await media.SeekAsync(0,Ct);
            Assert.True(frames.Pixels?.Changed>18000);
            Assert.False(frames.Resized);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>media.SeekAsync(0,new(true)));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(lab.Home.Home,"DiffPreviews")));
    }

    [Fact]
    public async Task SoundComparesPeaksAndMoviesSeekToSameClock()
    {
        using var lab=new Lab();
        using var second=new MediaLab();
        var service=Details(lab,second.Runner);
        var caps=await new EngineDiscovery(second.Runner).DetectAsync(MediaLab.Tools(),Ct);
        const string moviePath="Assets/Harbor.mkv",wav="Assets/Wave.wav";
        async Task Generate(Fixture f,string filter,int hz)
        {
            await second.Generate(Path.Combine(f.Project,moviePath),"-f","lavfi","-i",filter+":size=96x80:rate=25:duration=1","-c:v","ffv1");
            await second.Generate(Path.Combine(f.Project,wav),"-f","lavfi","-i",$"sine=frequency={hz}:duration=1");
        }
        await Generate(lab.F,"color=c=red",330);
        await Generate(second.Fixture,"color=c=black",880);
        var pair=await new ProjectDiff(Versions(lab)).CompareAsync(lab.Project,new(),new(VersionOrigin.Directory,second.Fixture.Project),null,Ct);
        using var movie=await service.MediaAsync(pair,pair.Changes.Single(x=>x.Path==moviePath),caps,Ct);
        var frames=await movie.SeekAsync(.5,Ct);
        Assert.Equal(.5,frames.Seconds);
        Assert.Equal(96*80,frames.Pixels!.Changed);
        using var sound=await service.MediaAsync(pair,pair.Changes.Single(x=>x.Path==wav),caps,Ct);
        // FFmpeg sine has 1/8 amplitude. The stereo mix distributes mono power across both channels.
        Assert.InRange(sound.WaveA!.Peaks.Max(),.087f,.09f);
        Assert.InRange(sound.WaveB!.Peaks.Max(),.087f,.09f);
        Assert.InRange(sound.WaveB!.Statistics.Seconds,.98,1.02);
    }
}
