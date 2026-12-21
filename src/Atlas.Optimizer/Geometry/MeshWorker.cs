using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Atlas.Infrastructure;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

[Flags]
internal enum MeshOps
{
    Deduplicate = 1, Border = 2, Normals = 4, PreserveUv = 8, Attributes = 16, Cache = 32,
    Overdraw = 64, Fetch = 128, Folds = 256, Trim = 512
}

internal sealed record ReducedPart(MeshPart Part, float Error, int UniqueVertices);

/// <summary>One process per foreground job, reused between parts and buffers.
/// Only length-prefixed binary data crosses this boundary. No user-controlled command line or file path.</summary>
internal sealed class MeshWorker : IDisposable
{
    readonly Process child;
    readonly BinaryReader reader;
    readonly BinaryWriter writer;
    readonly CancellationToken ct;
    readonly CancellationTokenSource timeout = new();
    readonly CancellationTokenRegistration cancel, expire;
    static readonly UTF8Encoding Utf8 = new(false);

    internal MeshWorker(CancellationToken token, string? installation = null)
    {
        ct = token;
        ct.ThrowIfCancellationRequested();
        Require(OperatingSystem.IsWindows() && Environment.Is64BitOperatingSystem &&
            BitConverter.IsLittleEndian && Marshal.SizeOf<MeshVertex>() == 88, "mesh-engine");
        try
        {
            var bin = SafeFileSystem.ExistingFile(Path.Combine(installation ?? AppContext.BaseDirectory, "MeshKit", "Atlas.Mesh.exe"));
            using var source = new FileStream(bin, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var digest = new StreamReader(typeof(MeshWorker).Assembly.GetManifestResourceStream("Atlas.Mesh.sha256")!);
            Require(source.Length <= 8 * MiB && Convert.ToHexStringLower(SHA256.HashData(source)) ==
                digest.ReadToEnd().Split(' ')[0], "mesh-engine");
            var start = new ProcessStartInfo(bin)
            {
                WorkingDirectory = Path.GetDirectoryName(bin)!, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, StandardInputEncoding = Utf8,
                RedirectStandardOutput = true, StandardOutputEncoding = Utf8,
            };
            child = Process.Start(start) ?? throw new MediaException("mesh-engine");
        }
        catch (Exception e) when (SafeFileSystem.Recoverable(e) || e is Win32Exception)
        {
            throw new MediaException("mesh-engine", "", e);
        }
        try
        {
            reader = new(new BufferedStream(child.StandardOutput.BaseStream, 65536), Utf8);
            writer = new(new BufferedStream(child.StandardInput.BaseStream, 65536), Utf8);
            cancel = ct.Register(Stop);
            expire = timeout.Token.Register(Stop);
        }
        catch { Stop(); child.Dispose(); throw; }
    }

    void Stop()
    {
        try { if (!child.HasExited) child.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
    }

    T Call<T>(int op, Action<BinaryWriter> send, Func<BinaryReader, T> receive)
    {
        ct.ThrowIfCancellationRequested();
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            writer.Write(0x334d5441);
            writer.Write(op);
            send(writer);
            writer.Flush();
            var result = receive(reader);
            Require(reader.ReadInt32() == 0x214d5441, "mesh-engine");
            ct.ThrowIfCancellationRequested();
            return result;
        }
        catch (IOException ex)
        {
            ct.ThrowIfCancellationRequested();
            if (timeout.IsCancellationRequested) throw new TimeoutException();
            int code = child.WaitForExit(1200) ? child.ExitCode : -1;
            throw new MediaException(code switch
            {
                12 => "mesh-limit", 13 => "mesh-index", 14 => "mesh-invalid",
                15 => "mesh-empty", 16 => "mesh-codec", _ => "mesh-engine"
            }, code.ToString(System.Globalization.CultureInfo.InvariantCulture), ex);
        }
        finally { timeout.CancelAfter(Timeout.Infinite); }
    }

    static void Blob(BinaryWriter w, ReadOnlySpan<byte> data)
    {
        w.Write(data.Length);
        w.Write(data);
    }
    internal static byte[] Blob(BinaryReader r, int max)
    {
        var data = GC.AllocateUninitializedArray<byte>(Count(r.ReadInt32(), max));
        r.BaseStream.ReadExactly(data);
        return data;
    }
    internal static string Text(BinaryReader r) => Utf8.GetString(Blob(r, 32768));

    internal static (MeshVertex[], int[]) Buffers(BinaryReader r, int vertexLimit, int indexLimit)
    {
        int vc = Count(r.ReadInt32(), vertexLimit, 1), ic = Count(r.ReadInt32(), indexLimit, 3);
        Require(ic % 3 == 0, "mesh-index");
        var vertices = GC.AllocateUninitializedArray<MeshVertex>(vc);
        var indices = GC.AllocateUninitializedArray<int>(ic);
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));
        return (vertices, indices);
    }

    internal T Import<T>(bool fbx, byte[] model, byte[] library, Func<BinaryReader, T> receive)
        => Call(2, w => { w.Write(fbx ? 1 : 0); Blob(w, model); Blob(w, library); }, receive);

    internal ReducedPart ProcessPart(MeshPart part, int target, float error, MeshOps options, byte[] locks)
    {
        Require(locks.Length == part.Vertices.Length);
        return Call<ReducedPart>(1, w =>
        {
            w.Write(part.Vertices.Length);
            w.Write(part.Indices.Length);
            w.Write((int)part.Channels);
            w.Write(target);
            w.Write((int)options);
            w.Write(error);
            w.Write(MemoryMarshal.AsBytes(part.Vertices.AsSpan()));
            w.Write(MemoryMarshal.AsBytes(part.Indices.AsSpan()));
            w.Write(locks);
        }, r =>
        {
            int vc = Count(r.ReadInt32(), part.Vertices.Length, 1), ic = Count(r.ReadInt32(), part.Indices.Length, 3);
            var achieved = r.ReadSingle();
            Require(float.IsFinite(achieved) && achieved >= 0);
            int unique = Count(r.ReadInt32(), part.Vertices.Length, vc);
            var result = part with { Vertices = GC.AllocateUninitializedArray<MeshVertex>(vc),
                Indices = GC.AllocateUninitializedArray<int>(ic), SourceIndexBits = vc <= 65535 ? 16 : 32 };
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(result.Vertices.AsSpan()));
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(result.Indices.AsSpan()));
            Validate(result, MaxParts, ct);
            return new(result, achieved, unique);
        });
    }

    internal byte[] Codec(bool encode, int mode, int stride, int count, int filter, ReadOnlyMemory<byte> input)
    {
        Require(stride > 0 && count > 0 && (long)stride * count <= MaxModel, "mesh-limit");
        return Call(encode ? 3 : 4, w =>
        {
            w.Write(mode); w.Write(stride); w.Write(count); w.Write(filter);
            Blob(w, input.Span);
        }, r =>
        {
            var bytes = Blob(r, encode ? 640 * MiB : count * stride);
            Require(encode ? bytes.Length > 0 : bytes.Length == count * stride, "mesh-codec");
            return bytes;
        });
    }

    public void Dispose()
    {
        cancel.Dispose();
        expire.Dispose();
        timeout.Dispose();
        Stop();
        child.WaitForExit(2000);
        try { writer.Dispose(); } catch (IOException) { }
        reader.Dispose();
        child.Dispose();
    }
}
