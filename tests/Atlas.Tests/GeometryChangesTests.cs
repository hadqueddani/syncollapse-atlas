using Atlas.Engineering;
using Atlas.Optimizer.Geometry;
using static Atlas.Tests.OptimizerQueueTests;

namespace Atlas.Tests;

public class GeometryChangesTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    const string Key = "Assets/Models/灯.obj";
    internal static string Revision(Fixture f,bool before)
    {
        f.Put("Assets/Models/coat.mtl","newmtl Coat\nKd "+(before?"1 0 0":"0 0 1")+"\n");
        return f.Put(Key,"mtllib coat.mtl\no Hatch\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nusemtl Coat\nf 1 2 3\n"+(before?"":"f 3 4 1\n"));
    }

    [Fact]
    public async Task MeshDiffReadsEverySidecarFromTheCorrespondingGitOrBackupTree()
    {
        using var lab=new GitLab();
        var f=lab.Fixture;
        Revision(f,true);
        var session=await lab.InitAsync();
        await lab.Git(lab.Root,"branch","start");
        var (_,p,backups)=BackupTests.Setup(f);
        var versions=new ProjectVersions(new(new(f.State)),backups);
        var diff=new ProjectDiff(versions);
        var service=new GeometryChanges(new());
        var first=await backups.CreateAsync(p,f.Destination,new(),Ct);
        Revision(f,false);
        await lab.Git(lab.Root,"commit","-am","Second marker");
        var second=await backups.CreateAsync(p,f.Destination,new(Incremental:true),Ct);
        var change=f.Put("Assets/Models/coat.mtl","newmtl Coat\nKd 0 1 0\n");
        foreach(var kind in new[]{VersionOrigin.Git,VersionOrigin.Backup})
        {
            bool git=kind==VersionOrigin.Git;
            var pair=await diff.CompareAsync(p,new(kind,git?"start":first.Key),new(kind,git?"main":second.Key),session,Ct);
            var row=Assert.Single(pair.Changes,x=>x.Path==Key);
            var models=await service.CompareAsync(pair,row,Ct);
            Assert.Equal(1,models.A.Asset.TriangleCount);
            Assert.Equal(2,models.B.Asset.TriangleCount);
            Assert.Equal(100,models.TriangleChange);
            Assert.Equal(1,models.A.Asset.Materials.First(m=>m.Name=="Coat").Color.X);
            Assert.Equal(1,models.B.Asset.Materials.First(m=>m.Name=="Coat").Color.Z);
            Assert.Equal(2,models.B.Asset.Sources.Length);
            Assert.Equal("newmtl Coat\nKd 0 1 0\n",File.ReadAllText(change));
        }
        var current=await diff.CompareAsync(p,new(VersionOrigin.Git,"start"),new(),session,Ct);
        var stamp=File.GetLastWriteTimeUtc(change);
        File.AppendAllText(change,"# changed after scan\n");
        await Assert.ThrowsAsync<IOException>(()=>service.CompareAsync(current,current.Changes.Single(x=>x.Path==Key),Ct));
        File.WriteAllText(change,"newmtl Coat\nKd 0 0 1\n");
        File.SetLastWriteTimeUtc(change,stamp);
        await Assert.ThrowsAsync<EngineeringException>(()=>service.CompareAsync(current,current.Changes.Single(x=>x.Path==Key),Ct));
    }

    [Fact]
    public async Task ComparingVerifiedExportRefusesAReplacedSidecar()
    {
        using var lab=new MediaLab();
        var (_,_,queue)=Services(lab);
        var f=lab.Fixture;
        string file=Revision(f,false);
        var job=Assert.Single((await queue.AddModelsAsync([file],new MeshRecipe{Format=GeometryFormat.Gltf},Ct)).Added);
        var plan=await queue.PlanModelsAsync([job.Id],f.Destination,false,Ct);
        await queue.RunModelsAsync(plan,null,Ct);
        var result=Assert.Single(lab.Db.ModelsHistory());
        Assert.True(result.Verified,result.Error);
        var level=Assert.Single(result.Output!.Levels);
        var service=new GeometryChanges(new());
        var pair=await service.CompareExportAsync(result,level,Ct);
        Assert.Equal(level,pair.ExportedLevel);
        var bin=Assert.Single(Directory.GetFiles(result.Output.Directory,"*.bin"));
        File.AppendAllText(bin,"corrupt");
        var error=await Assert.ThrowsAsync<Atlas.Optimizer.MediaException>(()=>service.CompareExportAsync(result,level,Ct));
        Assert.Equal("mesh-invalid",error.Code);
    }
}
