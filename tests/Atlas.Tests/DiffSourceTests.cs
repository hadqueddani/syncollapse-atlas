using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.VersionControl;

namespace Atlas.Tests;

public sealed class DiffSourceTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitReaderUsesOneProjectRawBlobsAndDoesNotTouchTheWorkingTree(bool nested)
    {
        using var lab=new GitLab();
        const string name="Assets/Ñ/基準 [2].bin";
        byte[] content=[0,1,10,0,255,4,13,26,13,10,33];
        string file=lab.Fixture.Put(name,"");
        File.WriteAllBytes(file,content);
        lab.Fixture.Put("Assets/empty.txt","");
        var git=await lab.InitAsync(parent:nested);
        await lab.Git(lab.Root,"branch","before/qa");
        Assert.Contains("refs/heads/before/qa",await git.BranchesAsync(Ct));
        if(nested)
        {
            File.WriteAllText(Path.Combine(lab.Fixture.Home,"outside.txt"),"private");
            await lab.Git(lab.Fixture.Home,"add","--","outside.txt");
            await lab.Git(lab.Fixture.Home,"commit","-m","other");
        }
        lab.Fixture.Put(name,"working");
        string status=await lab.Git(lab.Root,"status","--porcelain");
        var tree=await git.TreeAsync("HEAD",Ct);
        Assert.Equal(6,tree.Files.Count);
        Assert.Equal(content.LongLength,tree.Files[name].Bytes);
        Assert.DoesNotContain("outside.txt",tree.Files.Keys);
        int count=0;
        await tree.ReadAsync(tree.Files.Keys,(file,stream,ct)=>
        {
            using var data=new MemoryStream();
            stream.CopyTo(data);
            Assert.Equal(file.Bytes,data.Length);
            if(file.Path==name)Assert.Equal(content,data.ToArray());
            count++;
        },Ct);
        Assert.Equal(6,count);
        Assert.Equal(status,await lab.Git(lab.Root,"status","--porcelain"));
        Assert.Equal("working",File.ReadAllText(file));
        await Assert.ThrowsAsync<InvalidDataException>(()=>git.TreeAsync("--help",Ct));
        await Assert.ThrowsAsync<InvalidDataException>(()=>git.TreeAsync("HEAD:outside.txt",Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>tree.ReadAsync([name],(_,_,_)=>{},new(true)));
    }

    [Fact]
    public async Task IncrementalInspectionReadsVerifiedContentAndCannotEscapeTheManifest()
    {
        using var f=new Fixture().Unity();
        f.Put("Assets/Pañuelo.txt","versión inicial");
        var (_,p,service)=BackupTests.Setup(f);
        var full=await service.CreateAsync(p,f.Destination,new(),Ct);
        f.Put("Assets/Chart.txt","versión final");
        var delta=await service.CreateAsync(p,f.Destination,new(Incremental:true),Ct);
        var inspect=await service.InspectAsync(delta.Key,Ct);
        Assert.Contains(inspect.Files(Ct),f=>f.Path=="Assets/Pañuelo.txt" && f.Reused);
        Dictionary<string,MemoryStream> values=[];
        string[] names=["Assets/Pañuelo.txt","Assets/Chart.txt"];
        inspect.Read(names,key=>values[key]=new(),Ct);
        Assert.Equal("versión inicial",Encoding.UTF8.GetString(values[names[0]].ToArray()));
        Assert.Equal("versión final",Encoding.UTF8.GetString(values[names[1]].ToArray()));
        Assert.Throws<InvalidDataException>(()=>inspect.Read(["../escape"],_=>Stream.Null,Ct));
        File.Move(full.Location,full.Location+".deferred");
        Assert.Throws<InvalidDataException>(()=>inspect.Read([names[0]],_=>Stream.Null,Ct));
        Assert.Equal("versión inicial",File.ReadAllText(Path.Combine(p.Root,names[0])));
    }
}
