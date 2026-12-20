using System.Security.Cryptography;
using Atlas.Backups;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class ArchiveFormatTests
{
    [Fact]
    public void RoundTripsBoundedIndexAndRejectsDamage()
    {
        using var f = new Fixture().Unity();
        var ct = TestContext.Current.CancellationToken;
        var id=Guid.NewGuid();
        var path=Path.Combine(f.Destination,"sample.atlas");
        var p=new Project(1,new ProjectProbe().Inspect(f.Project));
        string digest;
        var bytes="abc"u8.ToArray();
        using(var output=File.Create(path))
        {
            ArchiveFormat.Begin(output,id);
            output.Write(bytes);
            digest=ArchiveFormat.Finish(output,p,id,Units.Now,new(),[
                new(new("Assets",0,Units.Now,true),Guid.Empty,0,""),
                new(new("Assets/波.cs",3,Units.Now),id,24,Convert.ToHexString(SHA256.HashData(bytes)))],ct);
        }
        var book=ArchiveFormat.Read(path,digest,ct);
        Assert.Equal(1,book.Info.Folders);
        Assert.Equal("Assets/波.cs",book.Rows[1].Item.Relative);
        Assert.Equal(p.Name,book.Info.ProjectName);
        Assert.Equal(3,book.Info.Bytes);
        Assert.Throws<InvalidDataException>(()=>ArchiveFormat.Read(path,new string('0',64),ct));
        using(var file=File.OpenWrite(path)) { file.Position=40; file.WriteByte(0xAA); }
        Assert.Throws<InvalidDataException>(()=>ArchiveFormat.Read(path,null,ct));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("D:/external")]
    [InlineData("Library/secret")]
    [InlineData("NUL.js")]
    [InlineData("other:stream")]
    [InlineData("Assets")]
    public void EvenValidDigestCannotAuthorizeUnsafePaths(string key)
    {
        using var f = new Fixture().Unity();
        var id=Guid.NewGuid();
        var p=new Project(1,new ProjectProbe().Inspect(f.Project));
        var path=Path.Combine(f.Destination,"crafted.atlas");
        var ct=TestContext.Current.CancellationToken;
        using(var stream=File.Create(path))
        {
            ArchiveFormat.Begin(stream,id);
            ArchiveFormat.Finish(stream,p,id,Units.Now,new(),[
                new(new("Assets",0,Units.Now,true),Guid.Empty,0,""),
                new(new(key,0,Units.Now),id,24,new string('0',64))],ct);
        }
        Assert.Throws<InvalidDataException>(()=>ArchiveFormat.Read(path,null,ct));
    }
}
