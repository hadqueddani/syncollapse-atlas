using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.VersionControl;

public sealed record GitChange(string Path, char Index, char Work, string ObjectId, string Mode, bool Submodule)
{
    public bool Conflict => Index == 'U' || Work == 'U' || (Index,Work) is ('D','D') or ('A','A');
    public bool Untracked => Index == '?';
    public bool Staged => !Conflict && Index is not ('.' or '?');
    public bool CanStage => !Conflict && Work != '.' && !Submodule;
    public string Code => new([Index,Work]);
}

public sealed record Revision(string Hash, string Author, long Utc, string Subject)
{
    public string Short => Hash[..Math.Min(Hash.Length,9)];
}

public sealed record Worktree(string Root, string Branch, string Head, string Upstream, int Ahead, int Behind,
    IReadOnlyList<GitChange> Changes)
{
    public bool Attached => Branch.Length > 0 && Branch != "(detached)";
    public bool HasCommits => Head.Length > 0 && Head != "(initial)";
    public bool Clean => Changes.Count == 0;
    public int StagedCount => Changes.Count(x => x.Staged);
    public bool Conflict => Changes.Any(x => x.Conflict);
}

public sealed record DiffText(string Text, bool Truncated);
public enum RemoteCommand { Fetch, Pull, Push }
public sealed record RemotePlan(RemoteCommand Command, string Branch, string Head, string Endpoint, string Stamp);

/// <summary>A Git session is created only after per-repository user consent. Consent is never saved in the catalog.</summary>
public sealed partial class GitSession
{
    readonly GitProcess cli;
    readonly string prefix;
    readonly string gitFolder;
    public string Root { get; }
    public string Repository { get; }
    public bool CanWrite => prefix == "" && Directory.Exists(gitFolder);
    public string Executable { get; }

    GitSession(string root,string repo,string executable)
    {
        Root = root;
        Repository = repo;
        Executable = executable;
        gitFolder = SafeFileSystem.Child(repo,".git");
        prefix = RelativePath.Comparer.Equals(root,repo) ? "" : RelativePath.Validate(Path.GetRelativePath(repo,root)) + "/";
        cli = new(root,executable);
    }

    public static string Locate(string configured) => GitProcess.Locate(configured);
    public static string Included => GitProcess.Included;

    public static async Task<GitSession> ConnectAsync(string project, string repository, string executable, bool trusted, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!trusted) throw new InvalidOperationException("Trust this repository before running Git.");
        var root = SafeFileSystem.Root(project);
        var repo = SafeFileSystem.Root(repository);
        if (!RelativePath.Under(root,repo,true)) throw new InvalidDataException("The project is outside the repository.");
        var program = Locate(executable);
        if (RelativePath.Under(program,repo)) throw new InvalidDataException("Use a trusted Git installation outside the repository.");
        var session = new GitSession(root,repo,program);
        await session.CheckRootAsync(ct).ConfigureAwait(false);
        return session;
    }

    async Task CheckRootAsync(CancellationToken ct)
    {
        _ = SafeFileSystem.Child(SafeFileSystem.Root(Repository),".git");
        if (!File.Exists(gitFolder) && !Directory.Exists(gitFolder)) throw new InvalidOperationException("Git worktree is unavailable.");
        var actual = (await cli.ExecuteAsync(["rev-parse","--show-toplevel"],ct).ConfigureAwait(false)).Text.TrimEnd('\r','\n');
        if (!SafeFileSystem.Root(actual).Equals(Repository,RelativePath.Comparison))
            throw new InvalidDataException("The Git worktree changed. Reopen the project.");
        if (CanWrite)
        {
            var actualGit = (await cli.ExecuteAsync(["rev-parse","--absolute-git-dir"],ct).ConfigureAwait(false)).Text.TrimEnd('\r','\n');
            if (!SafeFileSystem.Root(actualGit).Equals(gitFolder,RelativePath.Comparison))
                throw new InvalidDataException("Linked Git directories are read-only.");
        }
    }

    string Local(string recorded)
    {
        var key = RelativePath.Validate(recorded);
        if (!key.StartsWith(prefix,RelativePath.Comparison)) throw new InvalidDataException("Git reported a file outside the project.");
        return RelativePath.Validate(key[prefix.Length..]);
    }

    public async Task<Worktree> StatusAsync(CancellationToken ct)
    {
        await CheckRootAsync(ct).ConfigureAwait(false);
        var raw = await cli.ExecuteAsync(["status","--branch","--porcelain=v2","--no-renames",
            "--untracked-files=all","--ignore-submodules=none","-z","--","."],ct,64*1024*1024).ConfigureAwait(false);
        string branch = "", head = "", upstream="";
        int ahead = 0, behind = 0;
        var changes = new List<GitChange>();
        foreach (var entry in raw.Text.Split('\0',StringSplitOptions.RemoveEmptyEntries))
        {
            ct.ThrowIfCancellationRequested();
            if (entry.StartsWith("# branch.head ",StringComparison.Ordinal)) branch = entry[14..];
            else if (entry.StartsWith("# branch.oid ",StringComparison.Ordinal)) head = entry[13..];
            else if (entry.StartsWith("# branch.upstream ",StringComparison.Ordinal)) upstream = entry[18..];
            else if (entry.StartsWith("# branch.ab ",StringComparison.Ordinal))
            {
                var fields = entry[12..].Split(' ');
                if (fields.Length == 2)
                {
                    int.TryParse(fields[0].TrimStart('+'),out ahead);
                    int.TryParse(fields[1].TrimStart('-'),out behind);
                }
            }
            else if (entry.StartsWith("? ",StringComparison.Ordinal)) changes.Add(new(Local(entry[2..].TrimEnd('/')),'?','?',"","",entry.EndsWith('/')));
            else if (entry[0] is '1' or 'u')
            {
                int count = entry[0] == 'u' ? 11 : 9;
                var f = entry.Split(' ',count);
                if (f.Length != count || f[1].Length != 2) throw new InvalidDataException("Unrecognized Git status.");
                changes.Add(new(Local(f[^1]),f[1][0],f[1][1],f[^2],f[4],f[2].StartsWith('S')));
            }
            else if (entry[0]!='#') throw new InvalidDataException("Unrecognized Git record.");
        }
        return new(Root,branch,head,upstream,ahead,behind,changes);
    }

    public async Task<IReadOnlyList<Revision>> HistoryAsync(CancellationToken ct, int offset = 0)
    {
        var hasHead = await cli.ExecuteAsync(["rev-parse","--verify","--quiet","HEAD"],ct,optional:true).ConfigureAwait(false);
        if (hasHead.Exit!=0) return [];
        var raw = await cli.ExecuteAsync(["log","--no-show-signature","--no-decorate","-z","--max-count=100",
            "--skip="+Math.Max(0,offset).ToString(CultureInfo.InvariantCulture),"--format=%H%x00%an%x00%ct%x00%s","--","."],ct,2*1024*1024).ConfigureAwait(false);
        var data = raw.Text.Split('\0');
        var history = new List<Revision>();
        for (int i=0;i+3<data.Length;i+=4)
        {
            if (!ValidHash(data[i]) || !long.TryParse(data[i+2],out long unix)) throw new InvalidDataException("Invalid Git log record.");
            history.Add(new(data[i],data[i+1],DateTimeOffset.FromUnixTimeSeconds(unix).UtcTicks,data[i+3]));
        }
        return history;
    }

    const int DiffLimit = 256*1024;
    static bool ValidHash(string hash) => hash.Length is 40 or 64 && hash.All(char.IsAsciiHexDigit);

    public async Task<DiffText> ShowAsync(Revision revision, CancellationToken ct)
    {
        if (!ValidHash(revision.Hash)) throw new InvalidDataException("Invalid revision.");
        var response = await cli.ExecuteAsync(["show","--no-ext-diff","--no-textconv","--no-color","--no-renames",
            "--format=%s","--relative","--stat",revision.Hash,"--","."],ct,DiffLimit,allowTruncated:true).ConfigureAwait(false);
        return new(response.Text,response.Truncated);
    }

    public async Task<DiffText> DiffAsync(GitChange change, bool staged, CancellationToken ct)
    {
        var key = RelativePath.Validate(change.Path);
        var file = SafeFileSystem.Child(SafeFileSystem.Root(Root),key);
        if (change.Untracked)
        {
            if (!File.Exists(file)) return new("",false);
            var size = new FileInfo(file).Length;
            ct.ThrowIfCancellationRequested();
            return new(Streams.Text(file,DiffLimit),size>DiffLimit);
        }
        var args = new List<string> { "diff","--no-ext-diff","--no-textconv","--no-color","--relative","--no-renames" };
        if (staged) args.Add("--cached");
        args.AddRange(["--",key]);
        var diff = await cli.ExecuteAsync(args.ToArray(),ct,DiffLimit,allowTruncated:true).ConfigureAwait(false);
        return new(diff.Text,diff.Truncated);
    }

    public async Task<bool> UsesLfsAsync(string key, CancellationToken ct)
    {
        var path = RelativePath.Validate(key);
        var attr = await cli.ExecuteAsync(["check-attr","-z","filter","--",path],ct).ConfigureAwait(false);
        return attr.Text.EndsWith("\0filter\0lfs\0",StringComparison.Ordinal);
    }

    public async Task<bool> HasLfsAsync(CancellationToken ct)
    {
        var response = await cli.ExecuteAsync(["lfs","version"],ct,optional:true).ConfigureAwait(false);
        return response.Exit==0 && response.Text.StartsWith("git-lfs/",StringComparison.OrdinalIgnoreCase);
    }

    async Task<bool> HasSettingAsync(string name,CancellationToken ct)
    {
        var data=await cli.ExecuteAsync(["config","--get",name],ct,limit:4096,optional:true).ConfigureAwait(false);
        return data.Exit==0 && !string.IsNullOrWhiteSpace(data.Text);
    }

    public async Task<bool> HasIdentityAsync(CancellationToken ct) =>
        await HasSettingAsync("user.name",ct).ConfigureAwait(false) &&
        await HasSettingAsync("user.email",ct).ConfigureAwait(false);

    void WriteGuard(bool approved)
    {
        if (!approved || !CanWrite) throw new InvalidOperationException("Operation requires explicit approval and a repository at the project root.");
        foreach (var marker in new[]{"index.lock","MERGE_HEAD","CHERRY_PICK_HEAD","REVERT_HEAD","BISECT_LOG","rebase-merge","rebase-apply","sequencer"})
        {
            var path = SafeFileSystem.Child(gitFolder,marker);
            if (File.Exists(path) || Directory.Exists(path)) throw new InvalidOperationException("Finish the pending Git operation first.");
        }
    }

    public async Task StageAsync(GitChange selected, bool approved,CancellationToken ct)
    {
        WriteGuard(approved);
        var current = await StatusAsync(ct).ConfigureAwait(false);
        if (!selected.CanStage || !current.Changes.Contains(selected)) throw new InvalidOperationException("Refresh the selected change.");
        var target = SafeFileSystem.Child(SafeFileSystem.Root(Root),selected.Path);
        // A tracked file may now be a folder. Never turn a single-path approval into a recursive add.
        if (Directory.Exists(target)) throw new InvalidOperationException("Refresh the selected change.");
        if (File.Exists(target) && await UsesLfsAsync(selected.Path,ct).ConfigureAwait(false) &&
            (!await HasLfsAsync(ct).ConfigureAwait(false) ||
             (!await HasSettingAsync("filter.lfs.clean",ct).ConfigureAwait(false) &&
              !await HasSettingAsync("filter.lfs.process",ct).ConfigureAwait(false))))
            throw new InvalidOperationException("This path requires Git LFS. Select a full installation with the LFS filter configured.");
        await cli.ExecuteAsync(["add","--",selected.Path],ct).ConfigureAwait(false);
    }

    public async Task CommitAsync(Worktree reviewed,string message,bool approved,CancellationToken ct,
        string? authorName=null,string? authorEmail=null)
    {
        WriteGuard(approved);
        if (string.IsNullOrWhiteSpace(message) || message.Length>2000 || message.Contains('\0'))
            throw new ArgumentException("Use a commit message of 1–2,000 characters.");
        var current = await StatusAsync(ct).ConfigureAwait(false);
        if (!current.Attached || current.StagedCount==0 || current.Conflict)
            throw new InvalidOperationException("Stage at least one file on a branch and resolve conflicts first.");
        if (reviewed.Root!=Root || current.Branch!=reviewed.Branch || current.Head!=reviewed.Head ||
            !current.Changes.Where(x => x.Staged).SequenceEqual(reviewed.Changes.Where(x => x.Staged)))
            throw new InvalidOperationException("The branch or staged content changed. Review it again.");
        string[] identity=[];
        if (authorName!=null || authorEmail!=null)
        {
            var name=authorName?.Trim()??"";
            var email=authorEmail?.Trim()??"";
            if(name.Length is 0 or > 160 || email.Length is 0 or > 254 ||
                (name+email).Any(ch=>char.IsControl(ch) || ch is '<' or '>') ||
                email.Any(char.IsWhiteSpace) || email.IndexOf('@')<=0 ||
                email.Count(ch=>ch=='@')!=1 || email.EndsWith('@'))
                throw new ArgumentException("Enter a valid Git name and email.");
            identity=["-c","user.name="+name,"-c","user.email="+email];
        }
        else if(!await HasIdentityAsync(ct).ConfigureAwait(false))
            throw new InvalidOperationException("Enter a valid Git name and email.");
        await cli.ExecuteAsync([..identity,"commit","--no-status","-m",message.Trim()],ct).ConfigureAwait(false);
    }

    public async Task<RemotePlan> PrepareAsync(RemoteCommand action,CancellationToken ct)
    {
        if (!CanWrite || !Enum.IsDefined(action)) throw new InvalidOperationException("A repository at the project root is required.");
        var state = await StatusAsync(ct).ConfigureAwait(false);
        if (!state.Attached || !state.HasCommits || state.Branch.StartsWith('-') || state.Branch.Any(char.IsControl))
            throw new InvalidOperationException("Check out a branch with at least one commit.");
        await cli.ExecuteAsync(["check-ref-format","refs/heads/"+state.Branch],ct).ConfigureAwait(false);
        if (action == RemoteCommand.Pull && (!state.Clean || SafeFileSystem.EditorActive(Root)))
            throw new InvalidOperationException("Close Unity and use a clean working tree for pull.");
        string[] arguments = action == RemoteCommand.Push ? ["remote","get-url","--push","--all","origin"] : ["remote","get-url","--all","origin"];
        string raw = (await cli.ExecuteAsync(arguments,ct).ConfigureAwait(false)).Text.TrimEnd('\r','\n');
        if (raw.Length==0 || raw.Any(char.IsControl)) throw new InvalidOperationException("Use one origin URL.");
        var endpoint = DisplayRemote(raw);
        var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        return new(action,state.Branch,state.Head,endpoint,stamp);
    }

    static string DisplayRemote(string remote)
    {
        if (Path.IsPathFullyQualified(remote) && !remote.Contains("://"))
            return SafeFileSystem.Root(remote);
        if (Uri.TryCreate(remote,UriKind.Absolute,out var uri) && uri.Scheme is "https" or "ssh" or "file")
        {
            if (uri.IsFile) return SafeFileSystem.Root(uri.LocalPath);
            if (uri.Query.Length > 0 || uri.Fragment.Length>0 || uri.UserInfo.Contains(':') ||
                uri.Scheme=="https" && uri.UserInfo.Length>0)
                throw new InvalidDataException("Use an origin without embedded credentials or query parameters.");
            return uri.GetLeftPart(UriPartial.Scheme) + uri.Authority + uri.AbsolutePath;
        }
        int colon = remote.IndexOf(':');
        if (colon>0 && !remote.Contains("://") && !remote.Contains("::") && remote[..colon].Contains('@') &&
            !remote.Any(char.IsWhiteSpace) && !remote.Contains('?') && !remote.Contains('#'))
            return remote[(remote.IndexOf('@')+1)..];
        throw new InvalidDataException("Use an HTTPS, SSH or absolute local origin.");
    }

    public async Task ExecuteAsync(RemotePlan reviewed,bool approved,CancellationToken ct)
    {
        WriteGuard(approved);
        var fresh = await PrepareAsync(reviewed.Command,ct).ConfigureAwait(false);
        if (fresh != reviewed) throw new InvalidOperationException("Origin or the branch changed. Review the operation again.");
        string branch = "refs/heads/"+fresh.Branch;
        if (fresh.Command == RemoteCommand.Pull)
        {
            // git pull does not expose merge's --no-overwrite-ignore on all supported Git versions.
            // Fetch a single branch, pin the result to an object ID and recheck the approved local state.
            string tracking = "refs/remotes/origin/" + fresh.Branch;
            await cli.ExecuteAsync(["fetch","--no-prune","--no-tags","--no-recurse-submodules","--refmap=",
                "origin",branch+":"+tracking],ct,network:true).ConfigureAwait(false);
            var fetched = (await cli.ExecuteAsync(["rev-parse","--verify","FETCH_HEAD^{commit}"],ct).ConfigureAwait(false)).Text.Trim();
            var tracked = (await cli.ExecuteAsync(["rev-parse","--verify",tracking+"^{commit}"],ct).ConfigureAwait(false)).Text.Trim();
            WriteGuard(approved);
            if (!ValidHash(fetched) || fetched != tracked || await PrepareAsync(fresh.Command,ct).ConfigureAwait(false) != reviewed)
                throw new InvalidOperationException("Origin or the branch changed. Review the operation again.");
            await cli.ExecuteAsync(["merge","--ff-only","--no-overwrite-ignore","--no-squash","--no-autostash",
                "--no-stat","--no-edit",fetched],ct,network:true).ConfigureAwait(false);
            return;
        }
        string[] args = reviewed.Command switch
        {
            RemoteCommand.Fetch => ["fetch","--no-prune","--no-tags","--no-recurse-submodules","--refmap=","origin","refs/heads/*:refs/remotes/origin/*"],
            RemoteCommand.Push => ["push","--no-force","--no-follow-tags","--recurse-submodules=no","origin",branch+":"+branch],
            _ => throw new ArgumentOutOfRangeException(nameof(reviewed))
        };
        await cli.ExecuteAsync(args,ct,network:true).ConfigureAwait(false);
    }
}
