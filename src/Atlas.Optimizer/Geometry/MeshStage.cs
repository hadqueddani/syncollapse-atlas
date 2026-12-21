using System.Security.Cryptography;
using Atlas.Core;
using Atlas.Infrastructure;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public sealed record MeshArtifact(string Name, long Bytes, string Sha256);
internal sealed record MeshMember(string Name, string Identity);
internal sealed record MeshPending(string Id, string Destination, MeshMember[] Members);

internal sealed class MeshStage : IDisposable
{
    readonly Dictionary<string,string> items = new(RelativePath.Comparer);
    readonly Dictionary<string,string> verified = new(RelativePath.Comparer);
    readonly string id, destination;
    readonly Action<MeshPending>? journal;
    readonly LocalState state;
    bool published;
    internal string Root { get; }

    internal MeshStage(LocalState state, string destination, string id, Action<MeshPending>? journal)
    {
        this.state = state;
        this.id = id;
        this.destination = destination;
        this.journal = journal;
        Root = TempPath(destination, id);
        SafeFileSystem.RequireVacant(Root);
        Directory.CreateDirectory(Root);
        SafeFileSystem.Root(Root);
        Checkpoint();
    }

    static string TempPath(string destination, string id)
    {
        Require(Guid.TryParseExact(id, "N", out _), "unsafe");
        return SafeFileSystem.Child(SafeFileSystem.Root(Path.GetDirectoryName(destination)!), ".atlas-mesh-" + id + ".staging");
    }

    void Checkpoint() => journal?.Invoke(new(id, destination, items.Select(x => new MeshMember(x.Key, x.Value)).ToArray()));

    internal FileStream Create(string name, bool temporary = false)
    {
        var path = SafeFileSystem.Child(SafeFileSystem.Root(Root), RelativePath.ValidateName(name));
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072,
            temporary ? FileOptions.DeleteOnClose : FileOptions.SequentialScan);
        try
        {
            if (!temporary)
            {
                items.Add(name, StagingFile.Identify(stream.SafeFileHandle));
                if (items.Count <= 12 || items.Count % 64 == 0) Checkpoint();
            }
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    internal void Verified(MeshAsset model)
    {
        foreach (var source in model.Sources)
        {
            Require(items.ContainsKey(source.Relative), "mesh-verify");
            verified[source.Relative] = source.Hash;
        }
    }

    internal void Verified(string name, Stream output, CancellationToken ct)
    {
        Require(items.ContainsKey(name), "mesh-verify");
        output.Position = 0;
        verified[name] = Digest(output, ct);
    }

    internal MeshArtifact[] Hashes(CancellationToken ct)
    {
        Checkpoint();
        return items.Select(x =>
        {
            using var file = Hold(x.Key, x.Value);
            var hash = Digest(file, ct);
            if (verified.TryGetValue(x.Key, out var expected)) Require(hash == expected, "mesh-verify");
            return new MeshArtifact(x.Key, file.Length, hash);
        }).ToArray();
    }

    internal static string Digest(Stream file, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(131072);
        try
        {
            int n;
            while ((n = file.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, n);
            }
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    FileStream Hold(string leaf, string expected)
    {
        var path = SafeFileSystem.Child(SafeFileSystem.Root(Root), leaf);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 131072);
        try
        {
            Require(StagingFile.Identify(file.SafeFileHandle) == expected, "unsafe");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal void Publish(MeshArtifact[] files, CancellationToken ct)
    {
        Require(files.Length == items.Count, "unsafe");
        foreach (var artifact in files)
        {
            using var hold = Hold(artifact.Name, items[artifact.Name]);
            Require(hold.Length == artifact.Bytes && Digest(hold, ct) == artifact.Sha256, "mesh-verify");
        }
        Require(SafeFileSystem.Walk(Root,ct,includeDirectories:true).All(x => !x.Directory && items.ContainsKey(x.Relative)), "unsafe");
        var folder = SafeFileSystem.Root(Path.GetDirectoryName(destination)!);
        Require(ProjectPaths.UnityRoot(folder) == null && !ProjectPaths.Reserved(folder,state.Home), "unsafe");
        SafeFileSystem.RequireVacant(destination);
        SafeFileSystem.RequireVacant(destination + ".meta");
        ct.ThrowIfCancellationRequested();
        Directory.Move(SafeFileSystem.Root(Root), destination);
        published = true;
    }

    internal static void Recover(MeshPending pending, LocalState state)
    {
        var temp = TempPath(pending.Destination, pending.Id);
        if (!Directory.Exists(temp)) return;
        Require(ProjectPaths.UnityRoot(temp) == null && !ProjectPaths.Reserved(temp, state.Home), "unsafe");
        foreach (var member in pending.Members)
        {
            var path = SafeFileSystem.Child(SafeFileSystem.Root(temp), RelativePath.ValidateName(member.Name));
            StagingFile.RemoveOwned(path, member.Identity);
        }
        if (!Directory.EnumerateFileSystemEntries(SafeFileSystem.Root(temp)).Any())
            Directory.Delete(temp, recursive: false);
    }

    public void Dispose()
    {
        if (published) return;
        try { Recover(new(id, destination, items.Select(x => new MeshMember(x.Key,x.Value)).ToArray()), state); }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is MediaException) { state.Log("mesh-stage",ex); }
    }
}
