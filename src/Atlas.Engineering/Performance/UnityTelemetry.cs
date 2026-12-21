using System.Text;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public enum ConnectionState { Waiting, Receiving, Disconnected, Finalized }
public sealed record LiveReading(ConnectionState State,string Session,int Received,long[]? Latest,
    PerformanceEvent[] Markers,long[] Durations,string CompletedPath="",int Drops=0);

// The companion is the only producer. Connecting grants no commands, code or storage paths to a project.
// Polling is independent of the writer. A short read only advances to the last complete line.
public sealed class UnityTelemetry
{
    const int MaxRead=1024*1024, MaxLine=192*1024;
    readonly string directory;
    readonly TimeProvider clock;
    readonly Queue<long> durations=new();
    readonly Queue<PerformanceEvent> markers=new();
    readonly byte[] buffer=new byte[MaxRead];
    CheckPerformance check=new();
    CaptureHeader? header;
    string id="";
    long offset;
    DateTimeOffset last;
    DateTime latestWrite;
    long[]? latest;
    int rows;
    bool footer,closed;
    int drops;

    public UnityTelemetry(string directory,TimeProvider? clock=null)
    {
        this.directory=SafeFileSystem.Root(directory,false);
        this.clock=clock??TimeProvider.System;
    }

    static string SessionName(string file)
    {
        string name=Path.GetFileNameWithoutExtension(file);
        return name.StartsWith("performance-",StringComparison.Ordinal) && name.Length==44 && name.AsSpan(12).IndexOfAnyExcept("0123456789abcdef")<0?
            name[12..]:"";
    }

    string Find(CancellationToken ct)
    {
        if(!Directory.Exists(directory))return "";
        string root=SafeFileSystem.Root(directory);
        string newest="";
        DateTime modified=latestWrite;
        int seen=0;
        foreach(var file in Directory.EnumerateFiles(root,"performance-*.live",SearchOption.TopDirectoryOnly))
        {
            if(++seen>4096)throw new EngineeringException("largeReport");
            ct.ThrowIfCancellationRequested();
            string name=SessionName(file);
            if(name.Length==0)continue;
            var stamp=File.GetLastWriteTimeUtc(SafeFileSystem.ExistingFile(file));
            if(stamp>modified){newest=name;modified=stamp;}
        }
        // The writer can finish during enumeration. A published JSON for our current ID
        // takes priority over other live files, including older interrupted sessions.
        if(id.Length!=0 && File.Exists(SafeFileSystem.Child(root,"performance-"+id+".json")))return id;
        latestWrite=modified;
        return newest;
    }

    void Reset(string session)
    {
        id=session; offset=0; rows=0; footer=false; closed=false; drops=0;
        header=null; check=new(); latest=null; durations.Clear(); markers.Clear();
        last=clock.GetUtcNow();
    }

    public LiveReading Read(CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var now=clock.GetUtcNow();
        LiveReading Snapshot(ConnectionState state,string path="")=>
            new(state,id,check.Count,latest?.ToArray(),markers.ToArray(),durations.ToArray(),path,drops);
        ConnectionState Idle()=>id.Length==0?ConnectionState.Waiting:ConnectionState.Disconnected;
        try
        {
            if(id.Length==0 || (now-last).TotalSeconds>3)
            {
                string next=Find(ct);
                if(next.Length>0 && id!=next)Reset(next);
            }
            if(id.Length==0)return Snapshot(ConnectionState.Waiting);
            string root=SafeFileSystem.Root(directory);
            string completed=SafeFileSystem.Child(root,"performance-"+id+".json");
            string file=File.Exists(completed)?completed:SafeFileSystem.Child(root,"performance-"+id+".live");
            if(!File.Exists(file))return Snapshot(ConnectionState.Disconnected);
            using var stream=Streams.Read(SafeFileSystem.ExistingFile(file),shared:true);
            Guard.Require(stream.Length<=1024*Units.MiB,"largeReport");
            if(stream.Length<offset)Reset(id);
            stream.Position=offset;
            int used=stream.ReadAtLeast(buffer,MaxRead,false),start=0;
            for(int i=0;i<used;i++)
            {
                if(i-start>=MaxLine)throw new EngineeringException("largeReport");
                if(buffer[i]!='\n')continue;
                ct.ThrowIfCancellationRequested();
                Parse(buffer.AsSpan(start,i-start));
                offset+=i-start+1;
                start=i+1;
                last=now;
            }
            if(closed && file==completed)
            {
                Guard.Require(stream.Length==offset,"invalid");
                return Snapshot(ConnectionState.Finalized,file);
            }
            return Snapshot(now-last>TimeSpan.FromSeconds(3)?ConnectionState.Disconnected:
                header==null?ConnectionState.Waiting:ConnectionState.Receiving);
        }
        catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Snapshot(Idle());
        }
        catch(JsonException ex) {throw new EngineeringException("invalid",ex);}
    }

    void Parse(ReadOnlySpan<byte> bytes)
    {
        if(bytes.EndsWith("\r"u8))bytes=bytes[..^1];
        if(offset==0){Guard.Require(bytes.SequenceEqual("["u8),"schema");return;}
        Guard.Require(!closed);
        if(footer){Guard.Require(bytes.SequenceEqual("]"u8));closed=true;return;}
        if(header!=null)
        {
            Guard.Require(!bytes.IsEmpty && bytes[0]==',',"schema");
            bytes=bytes[1..];
        }
        var json=JsonSerializer.Deserialize<JsonElement>(bytes,Exchange.Json);
        if(header==null)
        {
            Guard.Require(json.ValueKind==JsonValueKind.Object,"schema");
            header=Exchange.Decode<CaptureHeader>(json);
            header.Check();
            Guard.Require(header.Device?.Id==id && header.Family==EvidenceKind.Performance,"schema");
            return;
        }
        if(json.ValueKind!=JsonValueKind.Object || !json.TryGetProperty("kind",out var type) || type.ValueKind!=JsonValueKind.String)
            throw new EngineeringException("schema");
        string kind=type.GetString()!;
        if(kind=="complete")
        {
            var end=Exchange.Decode<EndRecord>(json);
            Guard.Require(end.Count==rows && end.Issues is >=0 and <=10_000_000,"incomplete");
            check.Finish();
            drops=end.Issues;
            footer=true;
            return;
        }
        if(json.TryGetProperty("synthetic",out var flag))Guard.Require(flag.ValueKind==JsonValueKind.False ||
            flag.ValueKind==JsonValueKind.True && header.Synthetic,"schema");
        string validated=check.Check(kind,json,header);
        rows++;
        if(kind=="event")
        {
            markers.Enqueue(Exchange.Read<PerformanceEvent>(validated));
            if(markers.Count>64)markers.Dequeue();
        }
        else
        {
            var p=Exchange.Read<FramePacket>(validated);
            for(int i=1;i<p.Data.Length;i+=FramePacket.Stride)
            {
                durations.Enqueue(p.Data[i]);
                if(durations.Count>2048)durations.Dequeue();
            }
            latest=p.Data[^FramePacket.Stride..];
        }
    }

    public async Task FollowAsync(Func<LiveReading,Task> report,CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        do
        {
            var reading=await Task.Run(()=>Read(ct),ct).ConfigureAwait(false);
            await report(reading).ConfigureAwait(false);
            if(reading.State==ConnectionState.Finalized)return;
        }while(await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }
}
