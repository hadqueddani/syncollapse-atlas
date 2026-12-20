using System.Diagnostics;
using System.Text;
using Atlas.Infrastructure;
using Atlas.Unity;
using Atlas.VersionControl;

namespace Atlas.Tests;

internal sealed class GitLab : IDisposable
{
    public Fixture Fixture { get; } = new Fixture().Unity();
    public string Root => Fixture.Project;
    public string Remote => Path.Combine(Fixture.Home,"Remote Ω.git");
    public string Other => Path.Combine(Fixture.Home,"Second checkout");
    public CancellationToken Token => TestContext.Current.CancellationToken;
    public string Program { get; } = GitSession.Locate(OperatingSystem.IsWindows() ? GitSession.Included : "");

    public async Task<string> Git(string root, params string[] args)
    {
        if (!RelativePath.Under(root,Fixture.Home,true)) throw new InvalidOperationException("Not a test directory.");
        var psi = new ProcessStartInfo(Program)
        {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,StandardOutputEncoding=Encoding.UTF8,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach (var key in psi.Environment.Keys.Where(s=>s.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())
            psi.Environment.Remove(key);
        psi.Environment["GIT_TERMINAL_PROMPT"]="0";
        psi.Environment["GIT_ALLOW_PROTOCOL"]="file";
        foreach (var arg in new[]{"-c","commit.gpgsign=false","-c","user.name=Atlas Tests","-c","user.email=test@localhost"}.Concat(args)) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync(Token);
        var stderr = p.StandardError.ReadToEndAsync(Token);
        await p.WaitForExitAsync(Token);
        Assert.True(p.ExitCode==0,await stderr);
        return (await stdout).TrimEnd();
    }

    public async Task<GitSession> InitAsync(bool initial = true, bool parent = false)
    {
        string repo = parent ? Fixture.Home : Root;
        await Git(repo,"init","-b","main");
        await Git(repo,"config","user.name","Atlas Tests");
        await Git(repo,"config","user.email","test@localhost");
        await Git(repo,"config","commit.gpgsign","false");
        if (initial)
        {
            await Git(Root,"add","--",".");
            await Git(Root,"commit","-m","Harbor start");
        }
        return await GitSession.ConnectAsync(Root,repo,Program,true,Token);
    }

    public void Dispose()
    {
        foreach (var entry in SafeFileSystem.Walk(Fixture.Home,CancellationToken.None))
        {
            var path = SafeFileSystem.Child(Fixture.Home,entry.Relative);
            var attributes = File.GetAttributes(path);
            if ((attributes&FileAttributes.ReadOnly)!=0) File.SetAttributes(path,attributes&~FileAttributes.ReadOnly);
        }
        Fixture.Dispose();
    }
}

public sealed class GitTests
{
    [Fact]
    public async Task AuthorIsPerCommitAndLfsCannotBecomeABlob()
    {
        using var lab=new GitLab();
        var repo=await lab.InitAsync();
        var ct=lab.Token;
        Assert.True(await repo.HasIdentityAsync(ct));
        await lab.Git(lab.Root,"config","user.name","");
        await lab.Git(lab.Root,"config","user.email","");
        Assert.False(await repo.HasIdentityAsync(ct));
        lab.Fixture.Put("Assets/Signal.cs","class Signal { }");
        var change=Assert.Single((await repo.StatusAsync(ct)).Changes);
        await repo.StageAsync(change,true,ct);
        var state=await repo.StatusAsync(ct);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.CommitAsync(state,"No author",true,ct));
        await Assert.ThrowsAsync<ArgumentException>(()=>repo.CommitAsync(state,"Bad",true,ct,"Trouble\nName","x@localhost"));
        await repo.CommitAsync(state,"First author",true,ct,"Javi & 水","javi@example.test");
        Assert.False(await repo.HasIdentityAsync(ct));
        Assert.Equal("Javi & 水 <javi@example.test>",await lab.Git(lab.Root,"log","-1","--format=%an <%ae>"));
        lab.Fixture.Put(".gitattributes","*.wav filter=lfs diff=lfs merge=lfs -text\n");
        lab.Fixture.Put("Assets/pulse.wav","synthetic fixture");
        await lab.Git(lab.Root,"config","filter.lfs.clean","");
        await lab.Git(lab.Root,"config","filter.lfs.process","");
        await lab.Git(lab.Root,"config","filter.lfs.required","false");
        var path=(await repo.StatusAsync(ct)).Changes.Single(c=>c.Path=="Assets/pulse.wav");
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.StageAsync(path,true,ct));
        Assert.Contains("Git LFS",error.Message);
        Assert.Equal(0,(await repo.StatusAsync(ct)).StagedCount);
    }

    [Fact]
    public async Task InspectStageDiffCommitAndRefuseStaleIndex()
    {
        using var lab = new GitLab();
        var repo = await lab.InitAsync();
        var ct = lab.Token;
        var first = await repo.StatusAsync(ct);
        Assert.True(first.Clean);
        Assert.True(first.HasCommits);
        Assert.Equal("main",first.Branch);
        Assert.True(new ProjectProbe().Inspect(lab.Root).HasGit);
        var prior = Assert.Single(await repo.HistoryAsync(ct));
        Assert.Equal("Harbor start",prior.Subject);
        Assert.Contains("Wave.cs",(await repo.ShowAsync(prior,ct)).Text);
        lab.Fixture.Put("Assets/Wave.cs","class Wave { int Tide; }\n");
        const string name = "Assets/-olas [x] & 東京.txt";
        lab.Fixture.Put(name,"literal path content");
        lab.Fixture.Put("Assets/-olas x & 東京.txt","untouched");
        var state = await repo.StatusAsync(ct);
        var wave = state.Changes.Single(c => c.Path=="Assets/Wave.cs");
        var note = state.Changes.Single(c => c.Path==name);
        Assert.Contains("+class Wave { int Tide; }",(await repo.DiffAsync(wave,false,ct)).Text);
        Assert.Contains("literal path",(await repo.DiffAsync(note,false,ct)).Text);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.StageAsync(wave,false,ct));
        await repo.StageAsync(note,true,ct);
        state = await repo.StatusAsync(ct);
        Assert.Equal(name,Assert.Single(state.Changes,x=>x.Staged).Path);
        Assert.Contains("+literal path",(await repo.DiffAsync(note with { Index = 'A', Work='.' },true,ct)).Text);
        await repo.StageAsync(wave,true,ct);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.CommitAsync(state,"stale",true,ct));
        var current = await repo.StatusAsync(ct);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.CommitAsync(current,"no approval",false,ct));
        lab.Fixture.Put(name,"changed after staging");
        await lab.Git(lab.Root,"--literal-pathspecs","add","--",name);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.CommitAsync(current,"stale",true,ct));
        await repo.CommitAsync(await repo.StatusAsync(ct),"-m safe & español 東京",true,ct);
        Assert.Equal("-m safe & español 東京",(await repo.HistoryAsync(ct))[0].Subject);
        Assert.True(Assert.Single((await repo.StatusAsync(ct)).Changes).Untracked);
    }

    [Fact]
    public async Task NewRepoRulesLfsAndNestedReadOnlyScope()
    {
        using var lab = new GitLab();
        var ct = lab.Token;
        var repo = await lab.InitAsync(initial:false,parent:true);
        Assert.False(repo.CanWrite);
        var state = await repo.StatusAsync(ct);
        Assert.False(state.HasCommits);
        Assert.Empty(await repo.HistoryAsync(ct));
        Assert.Contains(state.Changes,x=>x.Path=="Assets/Wave.cs");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.StageAsync(state.Changes[0],true,ct));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>GitSession.ConnectAsync(lab.Root,lab.Fixture.Home,lab.Program,false,ct));
        Assert.Throws<InvalidOperationException>(()=>GitRules.Create(lab.Root,RuleFile.Ignore,false,ct));
        GitRules.Create(lab.Root,RuleFile.Ignore,true,ct);
        GitRules.Create(lab.Root,RuleFile.Attributes,true,ct);
        lab.Fixture.Put("Library/log","generated");
        Assert.DoesNotContain((await repo.StatusAsync(ct)).Changes,x=>x.Path.StartsWith("Library",StringComparison.Ordinal));
        Assert.True(GitRules.Inspect(lab.Root,RuleFile.Attributes).LfsPatterns>0);
        Assert.True(await repo.UsesLfsAsync("Assets/music.wav",ct));
        Assert.False(await repo.UsesLfsAsync("Assets/Wave.cs",ct));
        Assert.Throws<IOException>(()=>GitRules.Create(lab.Root,RuleFile.Attributes,true,ct));
        await Assert.ThrowsAsync<InvalidDataException>(()=>repo.UsesLfsAsync("../outside",ct));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>repo.StatusAsync(cts.Token));
    }

    [Fact]
    public async Task StageFileNeverStagesAnEntireReplacementDirectory()
    {
        using var lab = new GitLab();
        var repo = await lab.InitAsync();
        var ct = lab.Token;
        var path = Path.Combine(lab.Root,"Assets","Wave.cs");
        File.Move(path,Path.Combine(lab.Fixture.Home,"preserved.cs"));
        var deletion = Assert.Single((await repo.StatusAsync(ct)).Changes);
        lab.Fixture.Put("Assets/Wave.cs/something.txt","different scope");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.StageAsync(deletion,true,ct));
        Assert.Equal(0,(await repo.StatusAsync(ct)).StagedCount);
    }

    [Fact]
    public async Task PullDoesNotReplaceAnIgnoredLocalFile()
    {
        using var lab = new GitLab();
        lab.Fixture.Put(".gitignore","/Assets/LocalOnly.txt\n");
        var repo = await lab.InitAsync();
        var ct = lab.Token;
        await lab.Git(lab.Root,"init","--bare","-b","main",lab.Remote);
        await lab.Git(lab.Root,"remote","add","origin",lab.Remote);
        await repo.ExecuteAsync(await repo.PrepareAsync(RemoteCommand.Push,ct),true,ct);
        await lab.Git(lab.Root,"clone",lab.Remote,lab.Other);
        string local=lab.Fixture.Put("Assets/LocalOnly.txt","keep local");
        await File.WriteAllTextAsync(Path.Combine(lab.Other,"Assets","LocalOnly.txt"),"from remote",ct);
        await lab.Git(lab.Other,"add","--force","--","Assets/LocalOnly.txt");
        await lab.Git(lab.Other,"commit","-m","Introduce a tracked path");
        await lab.Git(lab.Other,"push","origin","main");
        var plan=await repo.PrepareAsync(RemoteCommand.Pull,ct);
        var failure=await Assert.ThrowsAsync<GitFailure>(()=>repo.ExecuteAsync(plan,true,ct));
        Assert.Contains("ignored files",failure.Message);
        Assert.Equal("keep local",File.ReadAllText(local));
        Assert.Equal(plan.Head,(await repo.StatusAsync(ct)).Head);
    }

    [Fact]
    public async Task RemoteOperationsStayLocalUseReviewedOriginAndRefuseDivergence()
    {
        using var lab = new GitLab();
        var repo = await lab.InitAsync();
        var ct = lab.Token;
        await lab.Git(lab.Root,"init","--bare","-b","main",lab.Remote);
        await lab.Git(lab.Root,"remote","add","origin",lab.Remote);
        var push = await repo.PrepareAsync(RemoteCommand.Push,ct);
        Assert.Equal(lab.Remote,push.Endpoint);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.ExecuteAsync(push,false,ct));
        await lab.Git(lab.Root,"remote","set-url","origin",lab.Fixture.Destination);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.ExecuteAsync(push,true,ct));
        await lab.Git(lab.Root,"remote","set-url","origin",lab.Remote);
        await repo.ExecuteAsync(push,true,ct);
        await lab.Git(lab.Root,"clone",lab.Remote,lab.Other);
        async Task AdvanceOther(string key)
        {
            await File.WriteAllTextAsync(Path.Combine(lab.Other,key),"edit",ct);
            await lab.Git(lab.Other,"add",key);
            await lab.Git(lab.Other,"commit","-m",key);
            await lab.Git(lab.Other,"push","origin","main");
        }
        await AdvanceOther("fresh.txt");
        await repo.ExecuteAsync(await repo.PrepareAsync(RemoteCommand.Fetch,ct),true,ct);
        Assert.False(File.Exists(Path.Combine(lab.Root,"fresh.txt")));
        await lab.Git(lab.Root,"branch","--set-upstream-to=origin/main");
        var behind = await repo.StatusAsync(ct);
        Assert.Equal("origin/main",behind.Upstream);
        Assert.Equal(1,behind.Behind);
        await repo.ExecuteAsync(await repo.PrepareAsync(RemoteCommand.Pull,ct),true,ct);
        Assert.True(File.Exists(Path.Combine(lab.Root,"fresh.txt")));
        await AdvanceOther("other.txt");
        lab.Fixture.Put("local.txt","local");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>repo.PrepareAsync(RemoteCommand.Pull,ct));
        await lab.Git(lab.Root,"add","local.txt");
        await lab.Git(lab.Root,"commit","-m","Independent revision");
        string original = await lab.Git(lab.Root,"rev-parse","HEAD");
        string remoteHead = await lab.Git(lab.Remote,"rev-parse","HEAD");
        var secondPush = await repo.PrepareAsync(RemoteCommand.Push,ct);
        await Assert.ThrowsAsync<GitFailure>(()=>repo.ExecuteAsync(secondPush,true,ct));
        var secondPull = await repo.PrepareAsync(RemoteCommand.Pull,ct);
        await Assert.ThrowsAsync<GitFailure>(()=>repo.ExecuteAsync(secondPull,true,ct));
        Assert.Equal(original,await lab.Git(lab.Root,"rev-parse","HEAD"));
        Assert.Equal(remoteHead,await lab.Git(lab.Remote,"rev-parse","HEAD"));
    }
}
