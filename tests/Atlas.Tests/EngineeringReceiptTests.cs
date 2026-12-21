using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.EngineeringRuleTests;

namespace Atlas.Tests;

public class EngineeringReceiptTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    const string Original="fileFormatVersion: 2\nguid: 12345678123456781234567812345678\nTextureImporter:\n  maxTextureSize: 4096\n";
    const string NewSetting="fileFormatVersion: 2\nguid: 12345678123456781234567812345678\nTextureImporter:\n  maxTextureSize: 2048\n";

    static async Task<(Project Project,OptimizationExecutor Service,ActionRecord Record)> Request(Lab lab)
    {
        string path=lab.F.Put(Sprite.Path,"synthetic payload");
        string meta=lab.F.Put(Sprite.Path+".meta",Original);
        lab.F.Put("Assets/Test.prefab","%YAML 1.1\n--- !u!1 &9\nGameObject:\n  m_Ref: {fileID: 5, guid: "+Sprite.Guid+", type: 3}\n");
        var p=await Scan(lab);
        var resource=Sprite with {SourceBytes=new FileInfo(path).Length,SourceHash=await Streams.HashAsync(path,Ct),
            MetaHash=await Streams.HashAsync(meta,Ct)};
        var mock=Json(new("atlas.inventory",1,"header",Units.Now,"Windows","AssetDatabase",p.Info.Version),resource);
        var capture=await new MemoryImporter(lab.Store).ImportAsync(p,lab.F.Put("fixture.json",mock),EvidenceKind.Inventory,Ct);
        var engine=Analysis(lab);
        var batch=await engine.RunAsync(p,new(),new(new("QA"),PlatformProfile.Defaults[0],new(),Inventory:capture),Ct);
        var item=Assert.Single(batch.Items,a=>a.Rule==Rule.TextureSize);
        Assert.Contains("Assets/Test.prefab",item.Dependencies);
        var plan=OptimizationPlanner.Make(batch,[item.Id],Ct);
        Assert.True(plan.Ready);
        var service=new OptimizationExecutor(lab.Store,lab.Catalog,lab.Home,engine,new(lab.Catalog,new(),new()));
        await service.PrepareAsync(p,plan,null,Ct);
        await Assert.ThrowsAsync<EngineeringException>(()=>service.RequestEditorAsync(p,plan.Id,"other",null,lab.F.Destination,Ct));
        var job=await service.RequestEditorAsync(p,plan.Id,plan.Id,null,lab.F.Destination,Ct);
        Assert.Equal(Original,File.ReadAllText(meta));
        return (p,service,job);
    }

    static EditorReceipt SyntheticReply(ActionRecord job,string afterHash)
    {
        var request=Exchange.Read<EditorRequest>(File.ReadAllText(job.Request));
        var item=request.Files.Single();
        return new("atlas.receipt",1,request.Id,request.Plan,request.ProjectKey,true,"ok",
            [new(item.Path,item.Guid,item.SourceHash,item.MetaHash,afterHash,"before","after",true,0,500,150,["Assets/Wave.cs"])]);
    }

    [Fact]
    public async Task ImpersonatedReceiptOrChangedHashNeverCompletesAnAction()
    {
        using var lab=new Lab();
        var (p,service,job)=await Request(lab);
        Task<ActionRecord> Check()=>service.ReconcileEditorAsync(p,job.Plan.Id,Ct);
        var pending=await Assert.ThrowsAsync<EngineeringException>(Check);
        Assert.Equal("receiptPending",pending.Code);
        void Reply(EditorReceipt response)=>lab.F.Put(OptimizationExecutor.ReceiptFolder+"/"+job.RequestKey+".json",Exchange.Pack(response));
        var mock=SyntheticReply(job,GitPreflight.Digest(NewSetting));
        Reply(mock with {ProjectKey=new string('a',64)});
        await Assert.ThrowsAsync<EngineeringException>(Check);
        Reply(mock);
        Assert.Equal("changed",(await Assert.ThrowsAsync<EngineeringException>(Check)).Code);
        lab.F.Put(Sprite.Path+".meta",NewSetting);
        Reply(mock with {Files=[mock.Files[0] with { SameReferences=false }]});
        await Assert.ThrowsAsync<EngineeringException>(Check);
        Reply(mock with {Files=[mock.Files[0] with { ImportErrors=2 }]});
        await Assert.ThrowsAsync<EngineeringException>(Check);
        Reply(mock);
        var result=await Check();
        Assert.Equal(ActionState.EditorApplied,result.State);
        Assert.True(result.Results.Single().GuidIntact);
        var undo=await service.RequestEditorAsync(p,job.Plan.Id,job.Plan.Id,null,lab.F.Destination,Ct,true);
        var packet=Exchange.Read<EditorRequest>(File.ReadAllText(undo.Request));
        Assert.Equal(GitPreflight.Digest(Original),packet.Files.Single().RestoreHash);
        lab.F.Put(Sprite.Path+".meta",Original);
        var reply=SyntheticReply(undo,GitPreflight.Digest(Original));
        var key=OptimizationExecutor.ReceiptFolder+"/"+undo.RequestKey+".json";
        lab.F.Put(key,Exchange.Pack(reply with {Files=[reply.Files[0] with {References=[]}]}));
        await Assert.ThrowsAsync<EngineeringException>(Check);
        lab.F.Put(key,Exchange.Pack(reply));
        var restored=await Check();
        Assert.Equal(ActionState.Restored,restored.State);
        Assert.True(restored.Results.Single().Reverted);
        Assert.False(restored.AppliedResults!.Single().Reverted);
    }

    [Fact]
    public async Task NoEditorRequestIsPublishedIfTheJournalCannotCommit()
    {
        using var lab=new Lab();
        using(var db=lab.Store.Open())
            db.Execute("""
                CREATE TRIGGER test_disk_full BEFORE UPDATE ON actions WHEN NEW.state='AwaitingEditor'
                BEGIN SELECT RAISE(ABORT, 'injected failure'); END
                """);
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(()=>Request(lab));
        Assert.Empty(Directory.GetFiles(lab.F.Destination,"Atlas-apply-*.json"));
        Assert.Empty(Directory.GetFiles(lab.F.Destination,"*.pending"));
    }

    [Fact]
    public async Task ExpiredPacketRequiresClosedEditorAndUnchangedOriginal()
    {
        using var lab=new Lab();
        var (p,service,job)=await Request(lab);
        Assert.Equal(0,lab.Store.MarkInterrupted());
        Assert.Equal(ActionState.AwaitingEditor,lab.Store.Action(p.Id,job.Plan.Id).State);
        lab.Store.Record(job with {Expires=1},ActionState.AwaitingEditor);
        lab.F.Put(Sprite.Path+".meta",NewSetting);
        await Assert.ThrowsAsync<EngineeringException>(()=>service.ReconcileEditorAsync(p,job.Plan.Id,Ct));
        lab.F.Put(Sprite.Path+".meta",Original);
        var result=await service.ReconcileEditorAsync(p,job.Plan.Id,Ct);
        Assert.Equal(ActionState.Cancelled,result.State);
        Assert.Equal("expired",result.Issue);
    }
}
