using Atlas.Infrastructure;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Atlas.Optimizer;

/// <summary>
/// Reserve a previously absent path. Windows denies moves or removal until the producer closes.
/// Recovery must recognize the same volume, file ID and creation time, in addition to the job path.
/// </summary>
internal sealed class StagingFile : IDisposable
{
    public string Path { get; }
    public string Identity { get; }
    public FileStream Writer { get; }

    public StagingFile(string path,bool allowExternalWriter=true)
    {
        Path=SafeFileSystem.Child(SafeFileSystem.Root(System.IO.Path.GetDirectoryName(path)!),
            System.IO.Path.GetFileName(path));
        Writer=new FileStream(Path,FileMode.CreateNew,FileAccess.ReadWrite,allowExternalWriter?FileShare.ReadWrite:FileShare.Read,
            65536,FileOptions.SequentialScan|FileOptions.Asynchronous);
        try { Identity=Identify(Writer.SafeFileHandle); }
        catch {Writer.Dispose();throw;}
    }

    public void RequireOwned()
    {
        if(Writer.SafeFileHandle.IsClosed)throw new MediaException("unsafe");
        using var check=File.OpenHandle(SafeFileSystem.ExistingFile(Path),FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        if(Identify(check)!=Identity)throw new MediaException("unsafe");
    }

    public async Task CopyVerifiedAsync(MediaInput source,CancellationToken ct)
    {
        await using var input=Streams.Read(source.Path,true);
        await input.CopyToAsync(Writer,131072,ct);
        await Writer.FlushAsync(ct);
        Writer.Flush(true);
        Writer.Position=0;
        if(Writer.Length!=source.Size || Convert.ToHexStringLower(
            await System.Security.Cryptography.SHA256.HashDataAsync(Writer,ct))!=source.Sha256)
            throw new MediaException("backup");
        RequireOwned();
    }

    public static void RemoveOwned(string path,string? key)
    {
        if(string.IsNullOrEmpty(key) || !File.Exists(path))return;
        path=SafeFileSystem.ExistingFile(path);
        using var current=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(Identify(current)==key)File.Delete(path);
    }

    public void Dispose() => Writer.Dispose();

    internal static string Identify(SafeFileHandle handle)
    {
        if(!OperatingSystem.IsWindows())return "birth-"+File.GetCreationTimeUtc(handle).Ticks;
        if(!GetFileInformationByHandle(handle,out var info))throw new IOException("Cannot query file identity.");
        return $"{info.Volume:X8}-{info.IndexHigh:X8}{info.IndexLow:X8}-{info.CreatedHigh:X8}{info.CreatedLow:X8}";
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInformation
    {
        public uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WrittenLow,WrittenHigh;
        public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInformation info);
}
