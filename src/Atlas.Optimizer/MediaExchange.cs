using System.Globalization;
using System.Text;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

/// <summary>Local interchange only. A preset never includes paths, executable arguments or output permissions.</summary>
public sealed class MediaExchange(LocalState state)
{
    public Preset ImportPreset(string absolute)
    {
        var file=SafeFileSystem.ExistingFile(absolute);
        if(!file.EndsWith(".json",StringComparison.OrdinalIgnoreCase))throw new MediaException("invalid-preset");
        var text=Streams.Text(file,64*1024,true);
        using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=24});
        if(doc.RootElement.ValueKind!=JsonValueKind.Object ||
           !doc.RootElement.TryGetProperty("schema",out var schema) || schema.ValueKind!=JsonValueKind.Number ||
           !schema.TryGetInt32(out int n) || n!=1 ||
           !doc.RootElement.TryGetProperty("options",out var options) || options.ValueKind!=JsonValueKind.Object ||
           !options.TryGetProperty("family",out _) || !options.TryGetProperty("format",out _))
            throw new MediaException("invalid-preset");
        return MediaJson.Read<Preset>(text).Validate();
    }
    public Task<string> ExportPresetAsync(Preset preset,string destination,CancellationToken ct)
    {
        preset.Validate();
        string stem=new(preset.Name.Select(c=>char.IsLetterOrDigit(c)||c is '-' or '_'?c:'_').ToArray());
        return Publish(destination,"Atlas-Preset-"+stem,"json",
            (s,c)=>JsonSerializer.SerializeAsync(s,preset,MediaJson.Pretty,c),ct);
    }

    public Task<string> ReportAsync(IEnumerable<MediaJob> jobs,string destination,bool csv,CancellationToken ct)
    {
        var name="Atlas-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
        return Publish(destination,name,csv?"csv":"json",async(stream,token)=>
        {
            if(csv)
            {
                await using var text=new StreamWriter(stream,new UTF8Encoding(true),65536,true);
                await text.WriteLineAsync("id,batch,updated_utc,status,error,mode,source,output,backup,source_sha256,output_sha256,input_bytes,verified_bytes,difference_bytes,reduction_pct,elapsed_ms,preset,encoder,fallback,format_in,format_out,width_in,height_in,width_out,height_out,seconds_in,seconds_out,fps_in,fps_out,channels_in,channels_out,hz_in,hz_out,psnr_db,metric,same_pixels,options_json,alerts_json,input_metadata_json,output_metadata_json,sound_json,engine,pcm_sha256,error_detail");
                foreach(var j in jobs)
                {
                    token.ThrowIfCancellationRequested();
                    var before=j.Source.Info;
                    var ok=j.Verified?j.Result:null;
                    var after=ok?.Info;
                    await text.WriteLineAsync(Row(j.Id,j.Batch,Utc(j.Updated),j.Status,j.Error,j.Mode,j.Source.Path,
                        ok?.Path,j.Backup,j.Source.Sha256,ok?.Sha256,j.Source.Size,ok?.Bytes,j.Delta,j.Reduction,
                        j.Elapsed,j.Preset,ok?.Encoder,ok?.Fallback,before.Format,after?.Format,
                        before.Width,before.Height,after?.Width,after?.Height,before.Duration,after?.Duration,
                        before.Fps,after?.Fps,before.Channels,after?.Channels,before.SampleRate,after?.SampleRate,
                        ok?.Psnr,ok?.Metric,ok?.IdenticalPixels,MediaJson.Pack(j.Options),MediaJson.Pack(j.Warnings),
                        MediaJson.Pack(before),MediaJson.Pack(after),MediaJson.Pack(ok?.Audio),ok?.Engine,ok?.PcmSha256,j.Detail));
                }
            }
            else
            {
                await using var json=new Utf8JsonWriter(stream,new JsonWriterOptions{Indented=true});
                json.WriteStartObject();
                json.WriteNumber("schema",1);
                json.WriteString("utc",DateTime.UtcNow);
                json.WriteString("metric","Input bytes minus verified output bytes. Copies require additional disk space.");
                json.WriteStartArray("jobs");
                long before=0,after=0;
                int count=0;
                foreach(var j in jobs)
                {
                    token.ThrowIfCancellationRequested();
                    JsonSerializer.Serialize(json,new{job=j,updatedUtc=Utc(j.Updated),j.Verified,differenceBytes=j.Delta,
                        reductionPercent=j.Reduction},MediaJson.Data);
                    if(j.Verified){count++;before+=j.Source.Size;after+=j.Result!.Bytes;}
                    if(json.BytesPending>65536)await json.FlushAsync(token);
                }
                json.WriteEndArray();
                json.WriteNumber("completed",count);
                json.WriteNumber("originalBytes",before);
                json.WriteNumber("verifiedBytes",after);
                json.WriteNumber("differenceBytes",before-after);
                json.WriteEndObject();
                await json.FlushAsync(token);
            }
        },ct);
    }
    static string Utc(long time)=>new DateTime(time,DateTimeKind.Utc).ToString("O",CultureInfo.InvariantCulture);
    static string Row(params object?[] fields) => string.Join(',',fields.Select(field=>
    {
        if(field==null)return "";
        if(field is IFormattable numeric && !field.GetType().IsEnum)return numeric.ToString(null,CultureInfo.InvariantCulture);
        string cell=field.ToString()!;
        if(cell.TrimStart() is [ '=' or '+' or '-' or '@', .. ] || cell is [ '\t' or '\r' or '\n', .. ])cell="'"+cell;
        return "\""+cell.Replace("\"","\"\"")+"\"";
    }));
    /// <summary>Use the same create-only output, reserved folder and staging protections for all Atlas reports.</summary>
    public Task<string> SaveReportAsync(string directory,string topic,string extension,
        Func<Stream,CancellationToken,Task> write,CancellationToken ct)
    {
        if(topic.Length is <1 or >48 || !topic.All(c=>char.IsAsciiLetterOrDigit(c) || c=='-') ||
            extension is not ("json" or "html" or "csv"))throw new ArgumentException(nameof(topic));
        string stamp=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
        return Publish(directory,$"Atlas-{topic}-{stamp}",extension,write,ct);
    }

    async Task<string> Publish(string destination,string stem,string extension,Func<Stream,CancellationToken,Task> write,CancellationToken ct)
    {
        var root=SafeFileSystem.Root(destination);
        if(ProjectPaths.Reserved(root,state) ||
            ProjectPaths.UnityRoot(root)!=null)throw new MediaException("external");
        var target=OutputPlanner.FreeName(root,stem,extension);
        var part=SafeFileSystem.Child(root,".atlas-report-"+Guid.NewGuid().ToString("N")+".pending");
        string? key=null;
        try
        {
            using(var file=new StagingFile(part,allowExternalWriter:false))
            {
                key=file.Identity;
                await write(file.Writer,ct);
                await file.Writer.FlushAsync(ct);
                file.Writer.Flush(true);
                file.RequireOwned();
            }
            ct.ThrowIfCancellationRequested();
            SafeFileSystem.Root(root);
            File.Move(part,target,false);
            return target;
        }
        finally
        {
            StagingFile.RemoveOwned(part,key);
        }
    }
}
