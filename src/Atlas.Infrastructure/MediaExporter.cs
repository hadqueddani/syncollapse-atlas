using System.Diagnostics;
using Atlas.Core;

namespace Atlas.Infrastructure;

public sealed class MediaExporter(PreviewService previews)
{
    public static string? Target(IndexEntry input) => input.Extension switch
    {
        ".wav" or ".mp3" or ".flac" or ".ogg" => "ogg",
        ".mp4" or ".mov" or ".webm" or ".mkv" or ".avi" => "webm",
        _ => PreviewService.ImageType(input.Extension) ? "png" : null
    };

    public static string ToolPath(string executable, string root)
    {
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable))
            throw new FileNotFoundException("Choose a trusted FFmpeg executable in Settings.");
        var tool = SafeFileSystem.ExistingFile(executable);
        if (!Path.GetFileName(tool).Equals(OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg", RelativePath.Comparison) ||
            RelativePath.Under(tool,root)) throw new InvalidDataException("Select a trusted FFmpeg installation outside the project.");
        return tool;
    }

    public Task<string> ExportAsync(Project source, IndexEntry row, string destination, string converter, CancellationToken ct)
        => Task.Run(async () =>
        {
            var root = SafeFileSystem.Root(source.Root);
            var target = Target(row) ?? throw new InvalidDataException("Unsupported input type.");
            destination = SafeFileSystem.Root(destination);
            if (RelativePath.Under(destination, root, true)) throw new InvalidDataException("Choose an export folder outside the project.");
            var expected = new Entry(row.Path, row.Bytes, row.ModifiedUtc);
            var path = SafeFileSystem.Child(root, row.Path);
            SafeFileSystem.RequireUnchanged(root, expected);
            string prefix = Path.GetFileNameWithoutExtension(row.Name);
            if (prefix.Length > 180) prefix = prefix[..180];
            string output = SafeFileSystem.Child(destination, $"{prefix}-atlas.{target}");
            for (int n = 2; File.Exists(output) || Directory.Exists(output); n++)
                output = SafeFileSystem.Child(destination, $"{prefix}-atlas-{n}.{target}");
            var temp = SafeFileSystem.Child(destination, $".atlas-{Guid.NewGuid():N}.pending");
            try
            {
                if (target == "png")
                {
                    var data = await previews.ReadAsync(root, row, ct, 1024).ConfigureAwait(false);
                    if (data.Png is not { Length: > 0 } png) throw new InvalidDataException("Image format or dimensions are unsupported.");
                    await using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await stream.WriteAsync(png, ct).ConfigureAwait(false);
                    stream.Flush(true);
                }
                else await ConvertAsync(path, temp, row.Extension, target, ToolPath(converter, root), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                SafeFileSystem.RequireUnchanged(root, expected);
                if (new FileInfo(temp).Length == 0) throw new IOException("No export data.");
                File.Move(temp, output);
                return output;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(SafeFileSystem.Child(destination, Path.GetFileName(temp)));
            }
        }, ct);

    static async Task ConvertAsync(string path, string output, string extension, string target, string executable, CancellationToken ct)
    {
        string demuxer = extension switch { ".mov" or ".mp4" => "mov", ".mkv" or ".webm" => "matroska", _ => extension[1..] };
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        string[] common = ["-hide_banner","-nostdin","-loglevel","error","-xerror","-threads","2","-protocol_whitelist",
            "pipe","-f",demuxer,"-i","pipe:0","-map_metadata","-1","-map_chapters","-1"];
        string[] media = target == "ogg" ? ["-map","0:a:0","-vn","-c:a","libvorbis","-q:a","5"] :
            ["-map","0:v:0","-map","0:a:0?","-vf","scale=-2:min(720\\,ih)","-c:v","libvpx-vp9","-threads","2","-crf","32",
                "-b:v","0","-deadline","good","-cpu-used","4","-c:a","libopus","-b:a","128k"];
        foreach (var arg in common.Concat(media).Concat(["-f",target,"pipe:1"])) start.ArgumentList.Add(arg);
        start.Environment.Remove("FFREPORT");
        await using var input = Streams.Read(path, true);
        await using var dest = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        using var process = Process.Start(start) ?? throw new IOException("Could not start FFmpeg.");
        void Kill()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        using var stop = ct.Register(Kill);
        async Task Input()
        {
            try { await input.CopyToAsync(process.StandardInput.BaseStream,ct).ConfigureAwait(false); }
            catch { Kill(); throw; }
            finally { process.StandardInput.Close(); }
        }
        async Task Output()
        {
            try { await process.StandardOutput.BaseStream.CopyToAsync(dest,ct).ConfigureAwait(false); }
            catch { Kill(); throw; }
        }
        try
        {
            await Task.WhenAll(Input(),Output(),process.StandardError.BaseStream.CopyToAsync(Stream.Null,ct),
                process.WaitForExitAsync(ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidDataException("FFmpeg could not decode the input or encode this format.");
            dest.Flush(true);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        finally { Kill(); }
    }
}
