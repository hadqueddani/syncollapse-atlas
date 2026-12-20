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
