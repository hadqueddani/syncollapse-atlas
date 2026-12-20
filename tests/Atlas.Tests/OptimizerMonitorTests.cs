using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Tests;

public sealed class OptimizerMonitorTests(ITestOutputHelper output)
{
    [Fact]
    public async Task SampleARealEncoderAndReleaseItsHandles()
    {
        using var lab=new MediaLab();
        var ct=MediaLab.Token;
        var caps=await new EngineDiscovery(lab.Runner).DetectAsync(MediaLab.Tools(),ct);
        var encoder=caps.Gpu("H.264")??caps.Cpu("H.264")!;
        var sample=Path.Combine(lab.Fixture.Destination,"Monitor.mp4");
        using var meter=new ResourceMeter(lab.Runner);
        var samples=new List<MediaUsage>();
        var job=lab.Runner.RunAsync(caps.RequireTool(),
            ["-nostdin","-n","-v","error","-filter_threads","1","-threads","1","-re",
             "-f","lavfi","-i","testsrc2=s=1280x720:r=30:d=3.2","-c:v",encoder,"-threads","2","-b:v","3000k",
             "-pix_fmt","yuv420p",sample],ct,TimeSpan.FromSeconds(40));
        while(!job.IsCompleted)
        {
            samples.Add(meter.Sample());
            await Task.Delay(240,ct);
        }
        var response=await job;
        response.Require("encode");
        var info=await lab.Probe.InspectAsync(sample,caps,ct);
        Assert.Equal("h264",info.Codec);
        Assert.InRange(info.Duration,3.15,3.25);
        var verifier=new MediaEncoder(lab.Runner,lab.Probe,new(lab.Runner));
        await verifier.DecodeAsync(sample,info,caps,2,ct);
        Assert.Contains(samples,s=>s.ActiveProcesses==1);
        Assert.Contains(samples,s=>s.Cpu>0);
        Assert.All(samples,s=>
        {
            Assert.InRange(s.Cpu,0,100);
            Assert.True(s.Memory>0);
            if(s.Gpu.HasValue)Assert.InRange(s.Gpu.Value,0,100);
        });
        Assert.Equal(0,meter.Sample().ActiveProcesses);
        string report=System.Text.Json.JsonSerializer.Serialize(new
        {
            utc=DateTime.UtcNow,engine=caps.Version,encoder,samples=samples.Count,
            note="One FFmpeg child at real time, synthetic 1280x720 30 fps H.264 for 3.2 seconds. 240 ms sampling interval.",
            gpuSamples=samples.Count(s=>s.Gpu.HasValue),
            peakSampledGpuPercent=samples.Max(s=>s.Gpu),
            peakSampledCpuPercent=samples.Max(s=>s.Cpu),
            peakSampledWorkingSetBytes=samples.Max(s=>s.Memory),
            decoded=true,activeAtEnd=lab.Runner.Active
        },MediaJson.Pretty);
        output.WriteLine(report);
        var path=Environment.GetEnvironmentVariable("ATLAS_MONITOR_REPORT");
        if(!string.IsNullOrWhiteSpace(path))
        {
            var parent=SafeFileSystem.Root(Path.GetDirectoryName(path)!);
            using var stream=new FileStream(SafeFileSystem.Child(parent,Path.GetFileName(path)),FileMode.CreateNew);
            await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(report+"\n"),ct);
        }
    }
}
