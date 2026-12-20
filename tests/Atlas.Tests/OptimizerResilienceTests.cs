using Atlas.Optimizer;
using Microsoft.Data.Sqlite;

namespace Atlas.Tests;

public sealed class OptimizerResilienceTests
{
    static void Execute(string path,string sql)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString());
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText=sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task MissingOverrideFallsBackToTheShippedEngineAndCancellationStillWins()
    {
        using var lab=new MediaLab();
        var discovery=new EngineDiscovery(lab.Runner);
        var missing=Path.Combine(lab.Fixture.Home,"other-machine","ffmpeg.exe");
        var fallback=await discovery.SelectAsync(missing,MediaLab.Token);
        Assert.True(fallback.Tools!.Bundled);
        Assert.Equal("default-tool",fallback.Issue);
        Assert.True(fallback.Supports("mp4"));
        Assert.True(fallback.Supports("flac"));
        var limited=await discovery.SelectAsync(missing,MediaLab.Token,lab.Fixture.Home);
        Assert.True(limited.Supports("png"));
        Assert.False(limited.Supports("mp4"));
        Assert.Equal("engine",limited.Issue);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>discovery.SelectAsync(missing,new CancellationToken(true)));
    }

    [Fact]
    public async Task BatchWriterCommitsEveryTransitionForIndependentReadersAndReleasesOnFailure()
    {
        using var lab=new MediaLab();
        var media=Assert.Single((await lab.Catalog.AnalyzeAsync([lab.Png()],Capabilities.Native(),new(),MediaLab.Token)).Files);
        var record=MediaJob.New(media,Presets.Default(media));
        using(lab.Db.BeginBatch())
        {
            Assert.Throws<MediaException>(()=>lab.Db.BeginBatch());
            lab.Db.Save(record);
            Assert.Equal(record.Id,Assert.Single(new MediaStore(lab.State).Pending()).Id);
            Assert.Throws<MediaException>(()=>lab.Db.Save(record with {Id="bad id"}));
            lab.Db.Save(record with {Status=MediaStatus.Running});
            Assert.Equal(record.Id,Assert.Single(new MediaStore(lab.State).Unfinished()).Id);
        }
        using var next=lab.Db.BeginBatch();
        lab.Db.Save(record with {Status=MediaStatus.Cancelled});
        Assert.Empty(new MediaStore(lab.State).Pending());
    }

    [Fact]
    public void PreservesCorruptJournalWithoutTouchingProjectCatalogOrBackups()
    {
        using var lab=new MediaLab();
        var saved=Directory.CreateDirectory(Path.Combine(lab.State.Home,"OptimizerRecovery")).FullName;
        var copy=Path.Combine(saved,"original.png");
        File.WriteAllText(copy,"preserved original");
        File.WriteAllText(lab.State.Database,"project catalogue sentinel");
        var broken="damaged SQLite header · original data"u8.ToArray();
        File.WriteAllBytes(lab.Db.Path,broken);
        Assert.Empty(lab.Db.Pending());
        Assert.NotNull(lab.Db.PreservedAt);
        Assert.Equal(broken,File.ReadAllBytes(Path.Combine(lab.Db.PreservedAt,"optimizer.sqlite3")));
        Assert.Equal("project catalogue sentinel",File.ReadAllText(lab.State.Database));
        Assert.Equal("preserved original",File.ReadAllText(copy));
        lab.Db.Save(new MediaSettings(Workers:4));
        Assert.Equal(4,new MediaStore(lab.State).Settings().Workers);
    }

    [Fact]
    public void FutureSchemaIsNeverResetAndInvalidJsonDoesNotBlockOtherRecords()
    {
        using var lab=new MediaLab();
        Assert.Empty(lab.Db.Pending());
        var preset=new Preset("Personal",new(Family.Image,"png"));
        lab.Db.Save(preset);
        Execute(lab.Db.Path,"""
            INSERT INTO profiles VALUES('broken','{');
            INSERT INTO preferences VALUES(1,'null');
            INSERT INTO jobs VALUES('untrusted',0,1,1,1,1,'{}','');
            """);
        Assert.Empty(lab.Db.Pending());
        Assert.Equal(preset,Assert.Single(lab.Db.Custom()));
        Assert.Equal(new MediaSettings(),lab.Db.Settings());
        Assert.True(lab.Db.InvalidRecords);
        Assert.Null(lab.Db.PreservedAt);
        Execute(lab.Db.Path,"PRAGMA user_version=777");
        var future=new MediaStore(lab.State);
        Assert.Equal("schema",Assert.Throws<MediaException>(()=>future.Settings()).Code);
        Assert.Null(future.PreservedAt);
        Execute(lab.Db.Path,"PRAGMA user_version=2");
        Assert.Equal(preset,Assert.Single(new MediaStore(lab.State).Custom()));
    }
}
