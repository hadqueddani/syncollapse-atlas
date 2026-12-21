using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using Microsoft.Data.Sqlite;
using static Atlas.Tests.OptimizerQueueTests;

namespace Atlas.Tests;

public sealed class MeshQueueTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    sealed class Hook(Action<MeshEvent> forward) : IProgress<MeshEvent>
    {
        public void Report(MeshEvent item)=>forward(item);
    }

    [Fact]
    public async Task PrioritiesPauseSharedLeaseAndDestinationFoldersPersistAcrossRestarts()
    {
        using var lab = new MediaLab();
        var (_,tx,queue) = Services(lab);
        var f = lab.Fixture;
        f.Put("Assets/North/Sail.stl", MeshLegacyTests.Stl);
        f.Put("Assets/South/Sail.stl", MeshLegacyTests.Stl);
        f.Put("Assets/South/bad.stl","broken");
        var recipe = MeshRecipe.For(GeometryPreset.LodGeneration);
        var selection = await queue.AddModelsAsync([Path.Combine(f.Project,"Assets")],recipe,Ct);
        Assert.Equal(2,selection.Added.Length);
        Assert.Single(selection.Problems);
        var south = selection.Added.Single(j=>j.Source.Relative.StartsWith("South"));
        await queue.EditModelsAsync([south.Id], null, 10,false,Ct);
        var pending = new MediaStore(lab.State).ModelsPending();
        Assert.Equal(south.Id,pending[0].Id);
        Assert.Equal(4,pending[1].Options.Levels.Length);
        var ids = pending.Select(j=>j.Id).ToArray();
        var plan = await queue.PlanModelsAsync(ids,f.Destination,true,Ct);
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Destination));
        TaskCompletionSource paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var batch = queue.RunModelsAsync(plan,new Hook(x =>
        {
            if (x.Id == south.Id && x.Stage == "done")
            {
                queue.Pause(true);
                paused.SetResult();
            }
        }),Ct);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(30),Ct);
        try
        {
            Assert.True(queue.Paused);
            Assert.True(queue.Running);
            Assert.Single(lab.Db.ModelsPending());
            Assert.Throws<MediaException>(() => tx.Lease());
            Assert.Throws<MediaException>(() => lab.Db.BeginBatch());
        }
        finally { queue.Pause(false); }
        var result = await batch;
        Assert.Equal(2,result.Processed);
        Assert.Equal(0,result.Failed);
        Assert.Empty(lab.Db.ModelsPending());
        var history = lab.Db.ModelsHistory();
        Assert.Equal(2, history.Length);
        Assert.All(history, j =>
        {
            Assert.True(j.Verified);
            Assert.Equal(4,j.Output!.Levels.Length);
            Assert.True(File.Exists(Path.Combine(j.Destination!,"LOD2.glb")));
            Assert.Equal(RelativePath.Parent(j.Source.Relative),Path.GetFileName(Path.GetDirectoryName(j.Destination)));
        });
        await Assert.ThrowsAsync<MediaException>(()=>queue.RunModelsAsync(plan,null,Ct));
    }

    [Fact]
    public async Task CancelOneContinueRemainingRetryAndRefuseMutatedPlan()
    {
        using var lab = new MediaLab();
        var (_,_,queue) = Services(lab);
        string north = lab.Fixture.Put("Assets/A.stl",MeshLegacyTests.Stl);
        string south = lab.Fixture.Put("Assets/B.stl",MeshLegacyTests.Stl);
        var selection = await queue.AddModelsAsync([north,south],new(),Ct);
        var set = selection.Added.Select(x=>x.Id).ToArray();
        string root = lab.Fixture.Destination;
        var original = await queue.PlanModelsAsync(set,root,false,Ct);
        await queue.EditModelsAsync([set[0]],null,5,false,Ct);
        await Assert.ThrowsAsync<MediaException>(() => queue.RunModelsAsync(original,null,Ct));
        var plan = await queue.PlanModelsAsync(set,root,false,Ct);
        var batch = await queue.RunModelsAsync(plan,new Hook(x =>
        {
            if (x.Id == set[0] && x.Stage == "checking") queue.Cancel(x.Id);
        }),Ct);
        Assert.Equal(1,batch.Cancelled);
        Assert.Equal(1,batch.Processed);
        var retry = await queue.RetryModelAsync(set[0],Ct);
        Assert.NotEqual(set[0],retry.Id);
        var retryPlan = await queue.PlanModelsAsync([retry.Id],root,false,Ct);
        await File.AppendAllTextAsync(north,"\n",Ct);
        var failed = await queue.RunModelsAsync(retryPlan,null,Ct);
        Assert.Equal(1,failed.Failed);
        Assert.Equal("changed",lab.Db.Model(retry.Id)!.Error);
    }

    [Fact]
    public async Task RecoverDistinguishesAbandonedStageAndAlreadyPublishedOutputByCompleteDigestSet()
    {
        using var lab = new MediaLab();
        var (_,tx,queue) = Services(lab);
        var file = lab.Fixture.Put("Assets/A.stl",MeshLegacyTests.Stl);
        var selection = await queue.AddModelsAsync([file],new(),Ct);
        var id = Assert.Single(selection.Added).Id;
        var plan = await queue.PlanModelsAsync([id],lab.Fixture.Destination,true,Ct);
        await queue.RunModelsAsync(plan,null,Ct);
        var published = lab.Db.Model(id)!;
        Assert.True(published.Verified);
        lab.Db.SaveModels([published with { Status = MediaStatus.Publishing }]);
        var abandon = MeshJob.New(published.Source,new()) with
        {
            Status = MediaStatus.Running, Destination = Path.Combine(lab.Fixture.Destination,"Second")
        };
        using var stage = new MeshStage(lab.State,abandon.Destination!,abandon.Id,pending =>
            lab.Db.SaveModels([abandon with { Pending = pending }]));
        using (var stream = stage.Create("LOD0.glb")) stream.WriteByte(17);
        string foreign = Path.Combine(stage.Root,"unchanged.txt");
        await File.WriteAllTextAsync(foreign,"safe",Ct);
        Assert.Equal(2,await tx.RecoverAsync(Ct));
        Assert.False(File.Exists(Path.Combine(stage.Root,"LOD0.glb")));
        Assert.Equal("safe",await File.ReadAllTextAsync(foreign,Ct));
        var recovered = lab.Db.Model(id)!;
        Assert.Equal("published-check",recovered.Error);
        Assert.NotNull(recovered.Output);
        Assert.Equal(MediaStatus.Interrupted,recovered.Status);
        await File.AppendAllTextAsync(Path.Combine(recovered.Destination!,"atlas-geometry.json"),"changed",Ct);
        lab.Db.SaveModels([published with { Status = MediaStatus.Publishing }]);
        Assert.Equal(1,await tx.RecoverAsync(Ct));
        Assert.Null(lab.Db.Model(id)!.Output);
        Assert.Equal(0,await tx.RecoverAsync(Ct));
    }

    [Fact]
    public void VersionTwoOptimizerJournalMigratesWithoutReplacingMediaPreferencesOrRecipes()
    {
        using var lab = new MediaLab();
        lab.Db.Save(new MediaSettings(Workers:5));
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=lab.Db.Path,Pooling=false}.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DROP TABLE mesh_profiles; DROP TABLE mesh_jobs; PRAGMA user_version=2;";
            command.ExecuteNonQuery();
        }
        var migrated = new MediaStore(lab.State);
        Assert.Equal(5,migrated.Settings().Workers);
        Assert.Empty(migrated.ModelsPending());
        migrated.SaveModels(new MeshSettings(new MeshRecipe{Reduction=39},Orthographic:true,History:180));
        migrated.SaveModelProfile(new("Móvil",MeshRecipe.For(GeometryPreset.Mobile)));
        var next = new MediaStore(lab.State);
        Assert.True(next.ModelSettings().Orthographic);
        Assert.Equal(39,next.ModelSettings().Recipe.Reduction);
        Assert.Equal(GeometryPreset.Mobile,Assert.Single(next.ModelProfiles()).Recipe.Preset);
        Assert.Equal(5,next.Settings().Workers);
    }
}
