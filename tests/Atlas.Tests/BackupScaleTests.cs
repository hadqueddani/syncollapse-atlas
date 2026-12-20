using System.Diagnostics;
using System.Text.Json;
using Atlas.Infrastructure;

namespace Atlas.Tests;

public sealed class BackupScaleTests
{
    [Fact]
    public async Task StreamWrittenDataAndRecoverAcrossPackBoundaries()
    {
        var ct=TestContext.Current.CancellationToken;
        using var f=new Fixture().Unity();
        bool large=Environment.GetEnvironmentVariable("ATLAS_BACKUP_SCALE")=="full";
        int blocks=large?1024:2;
        int small=large?2048:15;
        if (large && new DriveInfo(Path.GetPathRoot(f.Home)!).AvailableFreeSpace<6L*1024*Units.MiB)
            throw new IOException("Provide at least 6 GiB of free space on the temp volume.");
        var random=new Random(81273);
        var buffer=new byte[1024*1024];
        const string blob="Assets/Stream data.bytes";
        using(var file=File.Create(Path.Combine(f.Project,blob)))
        {
            for (int i=0;i<blocks;i++)
            {
                ct.ThrowIfCancellationRequested();
                random.NextBytes(buffer);
                await file.WriteAsync(buffer,ct);
            }
            file.Flush(true);
        }
        var smallDir=Directory.CreateDirectory(Path.Combine(f.Project,"Assets","Data")).FullName;
        for (int i=0;i<small;i++)
        {
            ct.ThrowIfCancellationRequested();
            random.NextBytes(buffer.AsSpan(0,16384));
            using var file=File.Create(Path.Combine(smallDir,$"copy-{i:D5}.bin"));
            file.Write(buffer,0,16384);
        }
        var (_,p,service)=BackupTests.Setup(f);
        var results=new List<object>();
        using var process=Process.GetCurrentProcess();
        async Task<OperationRecord> Measure(string phase,Func<Task<OperationRecord>> run)
        {
            process.Refresh();
            var cpu=process.TotalProcessorTime;
            var watch=Stopwatch.StartNew();
            var row=await run();
            watch.Stop();
            process.Refresh();
            Assert.Equal(phase=="restore" ? "restored" : "verified",row.Status);
            Assert.Equal(5+small,row.Count);
            results.Add(new {phase, logicalBytes=row.Bytes, packBytes=phase=="restore" ? (long?)null : new FileInfo(row.Location).Length,
                count=row.Count, elapsedMs=Math.Round(watch.Elapsed.TotalMilliseconds,1),
                cpuMs=Math.Round((process.TotalProcessorTime-cpu).TotalMilliseconds,1),
                peakProcessWorkingSet=process.PeakWorkingSet64 });
            return row;
        }
        var full=await Measure("full",()=>service.CreateAsync(p,f.Destination,new(),ct));
        var changed=Path.Combine(smallDir,"copy-00003.bin");
        var originalTime=File.GetLastWriteTimeUtc(changed);
        random.NextBytes(buffer.AsSpan(0,16384));
        using (var file=File.OpenWrite(changed)) file.Write(buffer,0,16384);
        File.SetLastWriteTimeUtc(changed,originalTime);
        var delta=await Measure("incremental",()=>service.CreateAsync(p,f.Destination,new(true),ct));
        Assert.True(new FileInfo(delta.Location).Length<new FileInfo(full.Location).Length/2);
        await Measure("verify",()=>service.VerifyAsync(delta.Key,ct));
        var copy=await Measure("restore",()=>service.RestoreAsync(delta.Key,f.Home,"Recovered",null,true,ct));
        int compared=0;
        foreach(var source in SafeFileSystem.Walk(f.Project,ct))
        {
            var a=SafeFileSystem.Child(f.Project,source.Relative);
            var b=SafeFileSystem.Child(copy.Location,source.Relative);
            Assert.Equal(await Streams.HashAsync(a,ct),await Streams.HashAsync(b,ct));
            compared++;
        }
        Assert.Equal(5+small,compared);
        if (large && Environment.GetEnvironmentVariable("ATLAS_BACKUP_REPORT") is string report)
        {
            var data=new {utc=DateTime.UtcNow,os=Environment.OSVersion.ToString(),cpuCount=Environment.ProcessorCount,
                runtime=Environment.Version.ToString(),blocksOfOneMiB=blocks,filesOf16KiB=small,compared,results};
            await File.WriteAllTextAsync(report,JsonSerializer.Serialize(data,new JsonSerializerOptions {WriteIndented=true}),ct);
        }
    }
}
