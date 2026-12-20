using Atlas.Core;

namespace Atlas.Infrastructure;

public sealed record Entry(string Relative, long Bytes, long Utc, bool Directory = false);

/// <summary>All externally supplied roots and descendants pass through these checks before use.</summary>
public static class SafeFileSystem
{
    public static bool Recoverable(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or NotSupportedException or System.Security.SecurityException or ArgumentException;

    public static string Root(string path, bool requireExists = true)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new InvalidDataException("Select an absolute local folder.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var drive = Path.GetPathRoot(full)!;
        if (OperatingSystem.IsWindows() && (drive.Length != 3 || new DriveInfo(drive).DriveType == DriveType.Network))
            throw new InvalidDataException("Network and device paths are unsupported.");
        if (full.Length > drive.Length)
        {
            var relative = RelativePath.Validate(full[drive.Length..]);
            CheckParts(drive, relative);
        }
        if (requireExists && !Directory.Exists(full)) throw new DirectoryNotFoundException("Folder is missing or inaccessible.");
        return full;
    }

    public static string Child(string root, string relative)
    {
        var key = RelativePath.Validate(relative);
        var final = RelativePath.Resolve(root, key);
        CheckExisting(root);
        CheckParts(root, key);
        return final;
    }

    static void CheckParts(string root, string key)
    {
        var part = root;
        foreach (var s in key.Split('/'))
        {
            part = Path.Combine(part, s);
            try { CheckExisting(part); }
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
        }
    }

    static void CheckExisting(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Links and junctions are outside the allowed scope.");
    }

    public static string ExistingFile(string absolute)
    {
        if (!Path.IsPathFullyQualified(absolute)) throw new InvalidDataException("Absolute file name required.");
        var parent = Root(Path.GetDirectoryName(absolute)!);
        var result = Child(parent, RelativePath.ValidateName(Path.GetFileName(absolute)));
        if (!File.Exists(result)) throw new FileNotFoundException("File was not found.");
        return result;
    }

    public static string NewDirectory(string parent, string name)
    {
        var path = Child(Root(parent), RelativePath.ValidateName(name));
        RequireVacant(path);
        return path;
    }

    public static void RequireVacant(string path)
    {
        try { _ = File.GetAttributes(path); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        throw new IOException("The destination already exists.");
    }

    public static void Separate(string first, string second)
    {
        if (RelativePath.Under(first, second, true) || RelativePath.Under(second, first, true))
            throw new InvalidDataException("Choose a separate folder outside the source tree.");
    }

    public static IEnumerable<Entry> Walk(string root, CancellationToken ct, Action<ScanIssue>? issue = null,
        Func<string, bool>? skip = null, bool includeDirectories = false)
    {
        root = Root(root);
        var pending = new Stack<(string Key, DirectoryInfo Folder)>();
        pending.Push(("", new DirectoryInfo(root)));
        void Report(string key, Exception ex)
        {
            if (issue is null) throw new IOException($"Unable to enumerate {key}", ex);
            issue(new(key, ex is UnauthorizedAccessException ? "access" : ex is InvalidDataException ? "unsafePath" : "io"));
        }
        var options = new EnumerationOptions
        {
            AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false,
            ReturnSpecialDirectories = false, BufferSize = 64 * 1024
        };
        while (pending.TryPop(out var dir))
        {
            ct.ThrowIfCancellationRequested();
            IEnumerator<FileSystemInfo> enumerator;
            try
            {
                if (dir.Key != "") Child(root, dir.Key);
                enumerator = dir.Folder.EnumerateFileSystemInfos("*", options).GetEnumerator();
            }
            catch (Exception ex) when (Recoverable(ex)) { Report(dir.Key, ex); continue; }
            using (enumerator)
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    FileSystemInfo info;
                    try
                    {
                        if (!enumerator.MoveNext()) break;
                        info = enumerator.Current;
                    }
                    catch (Exception ex) when (Recoverable(ex)) { Report(dir.Key, ex); break; }
                    var key = dir.Key.Length == 0 ? info.Name : dir.Key + "/" + info.Name;
                    if (skip?.Invoke(key) == true) continue;
                    Entry entry;
                    try
                    {
                        RelativePath.ValidateName(info.Name);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            if (issue is null) throw new InvalidDataException("Refusing to copy a link.");
                            issue(new(key, "link"));
                            continue;
                        }
                        if (info is DirectoryInfo sub)
                        {
                            pending.Push((key, sub));
                            if (!includeDirectories) continue;
                            entry = new(key, 0, info.LastWriteTimeUtc.Ticks, true);
                        }
                        else entry = new(key, ((FileInfo)info).Length, info.LastWriteTimeUtc.Ticks);
                    }
                    catch (Exception ex) when (Recoverable(ex)) { Report(key, ex); continue; }
                    yield return entry;
                }
            }
        }
    }

    public static Entry Stat(string root, string key)
    {
        var file = new FileInfo(Child(root, key));
        return new(key, file.Length, file.LastWriteTimeUtc.Ticks);
    }

    public static void RequireUnchanged(string root, Entry expected)
    {
        if (Stat(root, expected.Relative) != expected) throw new IOException("A file changed. Refresh before continuing.");
    }

    /// <summary>Check that a staged copy still represents the same source tree before publishing.</summary>
    public static void RequireSameSource(string root, IEnumerable<Entry> initial, Func<string, bool> skip,
        CancellationToken ct, ProgressGate gate)
    {
        var expected = new Dictionary<string, Entry>(RelativePath.Comparer);
        foreach (var item in initial)
        {
            ct.ThrowIfCancellationRequested();
            if (!expected.TryAdd(item.Relative, item))
                throw new IOException("The source contains ambiguous paths.");
        }
        int count = expected.Count;
        gate.Report("source", 0, count, force: true);
        foreach (var current in Walk(root, ct, skip: skip, includeDirectories: true))
        {
            // NTFS may expose delayed directory timestamps. Check exact directory names and membership,
            // plus the complete length and timestamp tuple of each file.
            if (!expected.Remove(current.Relative, out var start) || start.Relative != current.Relative ||
                start.Directory != current.Directory || (!current.Directory && start != current))
                throw new IOException("The source tree changed. Close other writers and retry.");
            gate.Report("source", count - expected.Count, count, current.Relative);
        }
        if (expected.Count != 0) throw new IOException("The source tree changed. Close other writers and retry.");
        ct.ThrowIfCancellationRequested();
    }

    public static bool EditorActive(string root)
    {
        var lockPath = Child(root, "Temp/UnityLockfile");
        if (!File.Exists(lockPath)) return false;
        try { using var handle = File.Open(lockPath, FileMode.Open, FileAccess.Read, FileShare.None); return false; }
        catch (Exception ex) when (Recoverable(ex)) { return true; }
    }
}
