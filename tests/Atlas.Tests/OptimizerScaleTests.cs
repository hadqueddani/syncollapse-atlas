using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Tests;

public sealed class OptimizerScaleTests(ITestOutputHelper output)
{
    [Fact]
    public async Task MixedBatchFromDiscoveryToReport()
    {
        var ct=MediaLab.Token;
        using var lab=new MediaLab();
        var tools=MediaLab.Tools();
        int count=int.TryParse(Environment.GetEnvironmentVariable("ATLAS_OPTIMIZER_COUNT"),out var n)?Math.Clamp(n,1,2000):2;
        var caps=await new EngineDiscovery(lab.Runner).DetectAsync(tools,ct);
        var audio=Path.Combine(lab.Fixture.Project,"Master.wav");
        await lab.Generate(audio,"-f","lavfi","-i","sine=frequency=440:duration=1.25:sample_rate=44100","-af","apad=pad_dur=0.45","-ac","2");
        var video=await OptimizerCodecTests.Movie(lab);
        var root=Path.Combine(lab.Fixture.Project,"Assets","Corpus");
        Directory.CreateDirectory(root);
        for(int i=0;i<count;i++)
        {
            ct.ThrowIfCancellationRequested();
            lab.Png($"Assets/Corpus/{i:D4} átlas.png",384,216,true,i);
            File.Copy(audio,Path.Combine(root,$"{i:D4} sonido.wav"));
            File.Copy(video,Path.Combine(root,$"{i:D4} 映画.mkv"));
        }
        var limits=new MediaSettings(Workers:2,Threads:2,Destination:lab.Fixture.Destination);
        var meter=new ResourceMeter(lab.Runner);
        var readings=new List<MediaUsage>();
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sampling=Task.Run(async()=>
        {
            using(meter)
            {
                while(!cancel.Token.IsCancellationRequested)
                {
                    readings.Add(meter.Sample());
                    try{await Task.Delay(320,cancel.Token);}
                    catch(OperationCanceledException){break;}
                }
            }
        },CancellationToken.None);
        try
        {
            var timer=Stopwatch.StartNew();
            var scan=await lab.Catalog.AnalyzeAsync([root],caps,limits,ct);
            Assert.Empty(scan.Problems);
            Assert.Equal(count*3,scan.Files.Count);
            long coldMs=timer.ElapsedMilliseconds;
            timer.Restart();
            var warm=await lab.Catalog.AnalyzeAsync([root],caps,limits,ct);
            Assert.Equal(count*3,warm.Reused);
            long warmMs=timer.ElapsedMilliseconds;
            var jobs=warm.Files.Select(x=>MediaJob.New(x,x.Info.Family==Family.Video?
                new("Software H.264",new(Family.Video,"mp4",Device:DeviceChoice.Cpu,Speed:Speed.Fast)):Presets.Default(x))).ToArray();
            var (planner,_,queue)=OptimizerQueueTests.Services(lab);
            timer.Restart();
            lab.Db.SaveJobs(jobs);
            var plan=planner.Prepare(jobs,OutputMode.External,limits,caps,ct);
            Assert.Equal(0,plan.Blocked);
            var events=new OptimizerQueueTests.Observer(e=>
            {
                if(e.Job is {} settled && e.Stage=="done" && !settled.Verified)
                    output.WriteLine($"{settled.Source.Name} {settled.Status} {settled.Error} {settled.Detail}");
            });
            var result=await queue.RunAsync(plan,events,ct);
            long queueMs=timer.ElapsedMilliseconds;
            await cancel.CancelAsync();
            await sampling;
            var history=lab.Db.History(count*3);
            output.WriteLine($"Processing {result.Processed} of {jobs.Length}, history={history.Count}, import {coldMs} ms, reimport {warmMs} ms, batch {queueMs} ms.");
            Assert.True(result.Processed==jobs.Length,string.Join(" ",history.Where(x=>!x.Verified)
                .Take(15).Select(j=>$"{j.Source.Name} {j.Error} / {j.Detail}")));
            Assert.Equal(jobs.Length,history.Count);
            Assert.Equal(0,lab.Runner.Active);
            Assert.Equal(jobs.Length,Directory.GetFiles(limits.Destination).Length);
            foreach(var job in history)
            {
                Assert.True(job.Verified);
                Assert.Equal(job.Source.Sha256,await Streams.HashAsync(job.Source.Path,ct));
                Assert.Equal(job.Result!.Sha256,await Streams.HashAsync(job.Result.Path,ct));
            }
            var exchange=new MediaExchange(lab.State);
            var csv=await exchange.ReportAsync(history,limits.Destination,true,ct);
            var json=await exchange.ReportAsync(history,limits.Destination,false,ct);
            Assert.Equal(1+jobs.Length,File.ReadLines(csv).Count());
            using var check=JsonDocument.Parse(File.ReadAllBytes(json));
            Assert.Equal(jobs.Length,check.RootElement.GetProperty("completed").GetInt32());
            Assert.Equal(result.Saved,check.RootElement.GetProperty("differenceBytes").GetInt64());
            Assert.NotEmpty(readings);
            var report=JsonSerializer.Serialize(new
            {
                utc=DateTime.UtcNow, os=Environment.OSVersion.VersionString, processors=Environment.ProcessorCount,
                engine=caps.Version,hardwareDetected=caps.ActiveHardware,countPerFamily=count,
                note="384x216 RGBA PNG to PNG, 1.7 s stereo WAV to FLAC, 0.75 s 320x256 FFV1 / PCM to software H.264 / AAC. Audio and video inputs repeated under distinct names. Includes verification. No UI.",
                limits.Workers,limits.Threads,coldMs,warmMs,queueMs,result,
                sampleCount=readings.Count,peakSampledWorkingSetBytes=readings.Max(u=>u.Memory),
                averageSampledCpuPercent=Math.Round(readings.Average(u=>u.Cpu),2),
                peakSampledCpuPercent=Math.Round(readings.Max(u=>u.Cpu),2),
                peakSampledGpuPercent=readings.Max(u=>u.Gpu),
                groups=history.GroupBy(h=>h.Source.Info.Family).Select(g=>new
                    {family=g.Key,files=g.Count(),sourceBytes=g.Sum(j=>j.Source.Size),outputBytes=g.Sum(j=>j.Result!.Bytes)})
            },MediaJson.Pretty);
            output.WriteLine(report);
            var measurement=Environment.GetEnvironmentVariable("ATLAS_MEASUREMENTS");
            if(!string.IsNullOrWhiteSpace(measurement))
            {
                var folder=SafeFileSystem.Root(Path.GetDirectoryName(measurement)!);
                using var writer=new FileStream(SafeFileSystem.Child(folder,Path.GetFileName(measurement)),FileMode.CreateNew);
                await writer.WriteAsync(System.Text.Encoding.UTF8.GetBytes(report+"\n"),ct);
            }
        }
        finally{await cancel.CancelAsync();await sampling;}
    }
}
