using System.Text.Json;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Tests;

public sealed class OptimizerExchangeTests
{
    static CancellationToken Ct=>MediaLab.Token;
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellingAnExportLeavesExistingFilesIntact(bool csv)
    {
        using var lab=new MediaLab();
        var exchange=new MediaExchange(lab.State);
        var output=lab.Fixture.Destination;
        var existing=Path.Combine(output,".atlas-report-unrelated.pending");
        await File.WriteAllTextAsync(existing,"user data",Ct);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        IEnumerable<MediaJob> StopWhenWriting()
        {
            Assert.Equal(2,Directory.GetFiles(output).Length);
            cancel.Cancel();
            yield return null!; // The cancellation check must precede reading this row.
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>
            exchange.ReportAsync(StopWhenWriting(),output,csv,cancel.Token));
        Assert.Equal(existing,Assert.Single(Directory.GetFiles(output)));
        Assert.Equal("user data",await File.ReadAllTextAsync(existing,Ct));
    }

    [Fact]
    public async Task JsonCsvAndTypedPresetsRoundTrip()
    {
        using var lab=new MediaLab();
        var ext=new MediaExchange(lab.State);
        var target=lab.Fixture.Destination;
        var preset=new Preset("=unsafe, commas",new(Family.Image,"png",Lossless:true,Compression:9));
        var path=await ext.ExportPresetAsync(preset,target,Ct);
        Assert.Equal(preset,ext.ImportPreset(path));
        Assert.NotEqual(path,await ext.ExportPresetAsync(preset,target,Ct));
        File.WriteAllText(path,"""{"name":"Name","schema":1,"options":{"family":"Image","format":"png","flags":"--unexpected"}}""");
        Assert.Throws<JsonException>(()=>ext.ImportPreset(path));
        File.WriteAllText(path,"""{"name":"Name","schema":1,"options":{"family":"Image","format":"../../.meta"}}""");
        Assert.Throws<MediaException>(()=>ext.ImportPreset(path));
        var input=Assert.Single((await lab.Catalog.AnalyzeAsync([lab.Png()],Capabilities.Native(),new(),Ct)).Files);
        var job=MediaJob.New(input,preset);
        lab.Db.Save(job);
        var (planner,_,queue)=OptimizerQueueTests.Services(lab);
        var plan=planner.Prepare([job],OutputMode.External,new(Destination:target),Capabilities.Native(),Ct);
        Assert.Equal(1,(await queue.RunAsync(plan,null,Ct)).Processed);
        var done=Assert.Single(lab.Db.History());
        var table=await ext.ReportAsync([done],target,true,Ct);
        var json=await ext.ReportAsync([done],target,false,Ct);
        var rows=File.ReadAllLines(table);
        Assert.Equal(2,rows.Length);
        Assert.Contains("\"'=unsafe, commas\"",rows[1]);
        Assert.Contains(done.Result!.Sha256,rows[1]);
        using var data=JsonDocument.Parse(File.ReadAllBytes(json));
        var root=data.RootElement;
        Assert.Equal(done.Delta,root.GetProperty("differenceBytes").GetInt64());
        var read=root.GetProperty("jobs")[0].GetProperty("job").Deserialize<MediaJob>(MediaJson.Data);
        Assert.Equal(done.Result,read!.Result);
        Assert.Equal(done.Source,read.Source);
        Assert.Equal(done.Options,read.Options);
        Assert.Equal("external",(await Assert.ThrowsAsync<MediaException>(()=>ext.ReportAsync([done],lab.Fixture.Project,false,Ct))).Code);
    }

    [Fact]
    public async Task RunningVideoCancellationReapsChildrenAndDeletesPendingFiles()
    {
        using var lab=new MediaLab();
        var caps=await new EngineDiscovery(lab.Runner).DetectAsync(MediaLab.Tools(),Ct);
        var path=Path.Combine(lab.Fixture.Project,"Largo.mkv");
        await lab.Generate(path,"-f","lavfi","-i","testsrc2=s=640x360:r=30:duration=5","-c:v","ffv1");
        var src=Assert.Single((await lab.Catalog.AnalyzeAsync([path],caps,new(),Ct)).Files);
        var (planner,_,queue)=OptimizerQueueTests.Services(lab);
        var job=MediaJob.New(src,new("Stress",new(Family.Video,"webm",Codec:"AV1",Device:DeviceChoice.Cpu,Speed:Speed.Slow)));
        lab.Db.Save(job);
        var plan=planner.Prepare([job],OutputMode.External,new(Destination:lab.Fixture.Destination),caps,Ct);
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(20000);
        var work=queue.RunAsync(plan,null,cts.Token);
        while(lab.Runner.Active==0 && !work.IsCompleted)await Task.Delay(10,cts.Token);
        Assert.True(lab.Runner.Active>0);
        await Task.Delay(80,Ct);
        await cts.CancelAsync();
        var done=await work;
        Assert.Equal(1,done.Cancelled);
        Assert.Equal(0,lab.Runner.Active);
        Assert.Empty(Directory.GetFiles(lab.Fixture.Destination));
        Assert.Equal(src.Sha256,await Streams.HashAsync(src.Path,Ct));
    }
}
