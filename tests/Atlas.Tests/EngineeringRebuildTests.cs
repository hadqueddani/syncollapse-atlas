using System.Diagnostics;
using Atlas.Engineering;
using Atlas.Core;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public class EngineeringRebuildTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    [Fact]
    public async Task ReviewChecksCompanionProjectApprovalAndNoExistingDestination()
    {
        using var lab=new Lab();
        var service=new UnityRebuild(lab.Catalog,new(),new(),lab.Import);
        var project=lab.Project;
        string parent=lab.F.Destination;
        Assert.False(UnityRebuild.CompanionInstalled(project.Root));
        var absent=await Assert.ThrowsAsync<EngineeringException>(()=>service.PrepareAsync(project,parent,new(),Ct));
        Assert.Equal("buildPackage",absent.Code);
        lab.F.Put("Packages/manifest.json","""{"dependencies":{"com.syncollapse.atlas":"file:../Companion"}}""");
        Assert.True(UnityRebuild.CompanionInstalled(project.Root));
        lab.F.Put("Packages/com.syncollapse.atlas/package.json","""{"name":"wrong"}""");
        Assert.False(UnityRebuild.CompanionInstalled(project.Root));
        lab.F.Put("Packages/com.syncollapse.atlas/package.json","""{"name":"com.syncollapse.atlas"}""");
        Assert.True(UnityRebuild.CompanionInstalled(project.Root));
        Assert.Throws<InvalidDataException>(()=>new UnityBuildRequest(project,project.Root,"unused"));
        var request=new UnityBuildRequest(project,parent,"unused");
        await Assert.ThrowsAsync<EngineeringException>(()=>service.RunAsync(request,"invalid",new(),Ct));
        Assert.False(Directory.Exists(request.Output));
        using(var locked=File.Open(lab.F.Put("Temp/UnityLockfile","busy"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Assert.Equal("editorOpen",(await Assert.ThrowsAsync<EngineeringException>(()=>service.PrepareAsync(project,parent,new(),Ct))).Code);
        lab.F.Put("ProjectSettings/ProjectVersion.txt","m_EditorVersion: 2022.3.40f1");
        Assert.Equal("stale",(await Assert.ThrowsAsync<EngineeringException>(()=>service.RunAsync(request,request.ApprovalId,new(),Ct))).Code);
        Assert.False(Directory.Exists(request.Output));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.PrepareAsync(project,parent,new(),new CancellationToken(true)));
    }

    [Fact]
    public void FixedArgumentsAndSeparatePaths()
    {
        using var f=new Fixture();
        var output=Directory.CreateDirectory(Path.Combine(f.Destination,"潮 & bell -fake")).FullName;
        var start=new ProcessStartInfo("unused");
        UnityRebuild.Arguments(start,output);
        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
        Assert.Equal(["-batchmode","-quit","-executeMethod","Syncollapse.Atlas.AtlasBuilds.RunBatch",
            "-atlasBuildFolder",output,"-logFile",Path.Combine(output,"Editor.log")],start.ArgumentList.ToArray());
        Assert.Empty(start.Arguments);
        var full=new ProcessStartInfo("unused");
        UnityRebuild.Arguments(full,output,cleanBuildCache:true);
        Assert.Equal(start.ArgumentList.Append("-atlasCleanBuildCache"),full.ArgumentList);
        Assert.DoesNotContain("-atlasCleanBuildCache",start.ArgumentList);
    }

    [Fact]
    public async Task MismatchedOrSyntheticBatchEvidenceNeverCommitted()
    {
        using var lab=new Lab();
        var p=lab.Project;
        var h=new CaptureHeader("atlas.build",1,"header",Units.Now,"StandaloneWindows64","Unity",p.Info.Version,
            "AtlasPlayer.exe","Release",OutputBytes:700,Detailed:true,Result:"Succeeded",Project:p.Name);
        string Report(CaptureHeader header)=>lab.F.Put("Export.json",Json(header,new BuildPart("file","Player_Data/assets",700)));
        foreach(var change in new[]{h with {Synthetic=true},h with {Project="different"},h with {Result="Failed"},
            h with {Label="Wrong.exe"},h with {Unity="wrong"},h with {Platform="Android"}})
            await Assert.ThrowsAsync<EngineeringException>(()=>lab.Import.ImportPlayerAsync(p,Report(change),Ct,null));
        Assert.Empty(lab.Store.History(p.Id,EvidenceKind.Build));
        var imported=await lab.Import.ImportPlayerAsync(p,Report(h),Ct,null);
        Assert.Equal(h,imported.Header);
        var view=await new BuildAnalysis(lab.Store).LoadAsync(imported,Ct);
        Assert.True(view.MissingPacked);
        Assert.Equal(BuildScope.Partial,view.Scope);
        Assert.Equal(BuildMetric.Output,view.Preferred);
    }
}
