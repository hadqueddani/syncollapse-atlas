using Atlas.Core;
using Atlas.Unity;
using Atlas.VersionControl;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record RevisionRow(Revision Data,Words L)
{
    public string Date => L.Date(Data.Utc);
}

public sealed partial class VersionControlModel(ShellModel shell) : SectionModel(shell), IDisposable
{
    GitSession? git;
    long project;
    string settings = "";
    int tab, offset;
    bool updating, disposed;
    CancellationTokenSource? detailRequest;
    public override Area Area => Area.VersionControl;
    public override object Inspector => this;
    public string Repository { get; private set; } = "";
    public bool IsRepository => Repository.Length>0;
    public bool Connected => git!=null && State!=null;
    internal GitSession? ReviewedSession(Project p)=>Connected && project==p.Id && settings==Shell.Options.GitExecutable &&
        RelativePath.Comparer.Equals(git?.Root,p.Root) && RelativePath.Comparer.Equals(git?.Repository,ProjectProbe.RepositoryRoot(p.Root))?git:null;
    public bool WriteAccess => Connected && git!.CanWrite;
    public bool ReadOnly => Connected && !WriteAccess;
    public bool CanCommit => WriteAccess && State is { StagedCount:>0, Attached:true, Conflict:false };
    public bool CanRemote => WriteAccess && State is { HasCommits:true, Attached:true };
    public bool ShowStart => !Connected && !Rules;
    public bool HasChanges => Selected!=null;
    public bool ShowChanges => Connected && tab==0;
    public bool ShowHistory => Connected && tab==1;
    public bool Rules => tab>=2;
    public bool IgnoreTab => tab==2;
    public bool AttributesTab => tab==3;
    public bool ShowDetails => Connected && !Rules;
    public bool IsClean => State?.Clean==true;
    public bool HasRevisions => Revisions.Count>0;
    public bool Earlier => offset>0;
    public bool Later => Revisions.Count==100;
    public bool IsStaged => Selected?.Staged==true;
    public bool IsWorking => Selected?.Work is not (null or '.');
    public bool CanStage => ShowChanges && WriteAccess && Selected?.CanStage==true;
    public bool CanInspect => Shell.Indexed && Selected is {Work:not 'D',Index:not 'D'};
    public bool IsProposal => Rules && (Propose || Rule?.Exists==false);
    public bool CanCreate => Rule?.Exists==false && (Repository=="" || (RelativePath.Comparer.Equals(Repository,Active?.Root)
        && Directory.Exists(System.IO.Path.Combine(Repository,".git"))));
    public bool CanCompare => Rule?.Exists==true;
    public string RulesText => IsProposal ? Rule?.Proposal ?? "" : Rule?.Contents ?? "";
    public string SelectedPath => Selected?.Path ?? "";
    public string GitVersion => git?.Executable ?? "";
    public string Intro => !Shell.HasProject ? L.SelectProjectHint : IsRepository ? L.GitHint : L.NoGit;
    public string Name => State?.Branch ?? "—";
    public string Tracking => State?.Upstream is not { Length:>0 } name ? L.NoUpstream :
        $"{name}   ·   {State.Ahead} {L.Ahead}   {State.Behind} {L.Behind}";
    public string Count => $"{L.GitChanges}   {State?.Changes.Count ?? 0:N0}";
    public string StagedCount => $"{L.GitStaged}   {State?.StagedCount ?? 0:N0}";
    public string StateLabel => Selected==null ? "—" : Selected.Conflict ? L.GitConflict : Selected.Untracked ? L.GitUntracked :
        $"{Label(Selected.Index)}  /  {Label(Selected.Work)}";
    public string LfsLabel => Lfs ? L.Detected : L.NotDetected;
    public string LfsCoverage => FilterLfs == null ? "—" : FilterLfs.Value ? L.Detected : L.NotDetected;
    public string SizeLimit => $"{L.GitFiles}  ·  {Shell.Options.GitLimitMiB:N0} MiB";
    public string DetailTitle => tab==1 ? Revision?.Data.Short ?? "" : Selected?.Untracked==true ? L.Preview : L.GitDiff;
    public string HistoryRange => Revisions.Count==0 ? "" : $"{offset+1}–{offset+Revisions.Count}";
    public int LfsPatterns {get;private set;}
    public bool Lfs {get;private set;}
    public Worktree? State {get;private set;}
    public IReadOnlyList<GitChange> Changes => State?.Changes ?? [];
    public IReadOnlyList<RevisionRow> Revisions {get;private set;} = [];
    public GitRule? Rule {get;private set;}
    [ObservableProperty] private bool propose;
    [ObservableProperty] private RevisionRow? revision;
    [ObservableProperty] private GitChange? selected;
    [ObservableProperty] private bool staged;
    [ObservableProperty] private string message = "";
    [ObservableProperty] private bool loading;
    [ObservableProperty] private bool? filterLfs;
    [ObservableProperty] private string text = "";
    [ObservableProperty] private bool cropped;

    string Label(char status) => status switch
    {
        'M'=>L.GitModified,'D'=>L.GitDeleted,'A'=>L.GitAdded,'.'=>"—",_=>status.ToString()
    };

    public override async Task EnterAsync()
    {
        if (Active?.Id != project || settings!=Shell.Options.GitExecutable || !RelativePath.Comparer.Equals(git?.Root ?? Active?.Root,Active?.Root))
        {
            Disconnect();
            project = Active?.Id ?? 0;
            settings = Shell.Options.GitExecutable;
        }
        Repository = Active==null ? "" : ProjectProbe.RepositoryRoot(Active.Root) ?? "";
        if (git!=null && !RelativePath.Comparer.Equals(Repository,git.Repository)) Disconnect();
        Changed();
        if (Rules) await ReadRuleAsync();
        else if (git!=null && !Shell.Busy) await UpdateAsync();
    }

    public override Task RefreshAsync() => EnterAsync();

    [RelayCommand] public Task ConnectAsync() => Run(L.GitTrust,async ct =>
    {
        if (Active is not {} p || Repository=="") return;
        string program;
        var configured=Shell.Options.GitExecutable;
        bool missing=!string.IsNullOrWhiteSpace(configured) && !File.Exists(configured);
        try { program=GitSession.Locate(missing?GitSession.Included:configured); }
        catch(FileNotFoundException) { Shell.Notify(L.GitNeedInstall,true); return; }
        var warning=missing?L.T("Custom Git path unavailable. Review the included executable below.",
            "La ruta de Git no está disponible. Revisa el ejecutable incluido.")+"\n\n":"";
        if (!await Ui.Confirm(L.GitTrust,warning+L.GitTrustHint,L.Continue,[Repository,program])) return;
        var established = await Task.Run(()=>GitSession.ConnectAsync(p.Root,Repository,program,true,ct),ct);
        bool available = await established.HasLfsAsync(ct);
        if (disposed || Active?.Id!=p.Id) return;
        git=established;
        Lfs=available;
        try { await LoadAsync(ct); }
        catch { Disconnect(); throw; }
    });

    [RelayCommand] public void Disconnect()
    {
        Leave();
        git = null;
        State = null;
        Rule = null;
        updating=true;
        Selected=null;
        Revision=null;
        Revisions=[];
        Text=Message="";
        Lfs=false;
        LfsPatterns=tab=offset=0;
        updating=false;
        Changed();
    }

    [RelayCommand] public Task UpdateAsync() => Run(L.Refresh,async ct =>
    {
        if (Rules) { await ReadRuleAsync(); return; }
        if (git!=null) await LoadAsync(ct);
    });

    async Task LoadAsync(CancellationToken ct)
    {
        if (git is not { } session) return;
        Leave();
        var state=await Task.Run(()=>session.StatusAsync(ct),ct);
        var lfsPatterns=await Task.Run(()=>GitRules.Inspect(session.Root,RuleFile.Attributes).LfsPatterns,ct);
        if (git!=session || disposed) return;
        updating=true;
        var previous=Selected?.Path;
        Selected=null;
        State=state;
        OnPropertyChanged(nameof(Changes));
        LfsPatterns=lfsPatterns;
        Selected=Changes.FirstOrDefault(x=>x.Path==previous) ?? Changes.FirstOrDefault();
        Staged=Selected is {Work:'.',Staged:true};
        Changed();
        updating=false;
        if (tab==1) await HistoryAsync(ct);
        else if (tab==0) await ReadDetailsAsync();
    }

    [RelayCommand] public Task TabAsync(string value) => Run(L.Refresh,async ct =>
    {
        if (!int.TryParse(value,out var n) || n is <0 or >3 || (n==1 && git==null)) return;
        Leave();
        tab=n;
        offset=0;
        Changed();
        if (Rules) await ReadRuleAsync();
        else if (ShowHistory) await HistoryAsync(ct);
        else if (git!=null) await LoadAsync(ct);
    });

    [RelayCommand] Task HistoryPageAsync(string direction) => Run(L.Refresh,async ct =>
    {
        offset=Math.Max(0,offset+(direction=="+" ? 100 : -100));
        await HistoryAsync(ct);
    });

    async Task HistoryAsync(CancellationToken ct)
    {
        if (git is not {} session) return;
        var rows=await session.HistoryAsync(ct,offset);
        if (disposed || session!=git) return;
        updating=true;
        Revision=null;
        Revisions=rows.Select(x=>new RevisionRow(x,L)).ToArray();
        OnPropertyChanged(nameof(Revisions));
        Revision=Revisions.FirstOrDefault();
        Changed();
        updating=false;
        await ReadDetailsAsync();
    }

    partial void OnSelectedChanged(GitChange? value)
    {
        if (updating || tab!=0) return;
        updating=true;
        Staged=value is {Work:'.',Staged:true};
        updating=false;
        _=Safe(ReadDetailsAsync);
    }
    partial void OnRevisionChanged(RevisionRow? value) { if (!updating && tab==1) _=Safe(ReadDetailsAsync); }
    partial void OnStagedChanged(bool value) { if (!updating && tab==0) _=Safe(ReadDetailsAsync); }
    partial void OnProposeChanged(bool value) { OnPropertyChanged(nameof(IsProposal)); OnPropertyChanged(nameof(RulesText)); }

    [RelayCommand] void Diff(string cached) => Staged=cached=="1";

    async Task ReadDetailsAsync()
    {
        detailRequest?.Cancel(); detailRequest?.Dispose(); detailRequest=new();
        var ct=detailRequest.Token;
        Text=""; Cropped=false; FilterLfs=null;
        var change = Selected;
        var revision=Revision;
        var cached=Staged;
        bool history=tab==1;
        Changed();
        if (git is not {} session || (history ? revision==null : change==null) || Shell.Page!=this) return;
        Loading=true;
        try
        {
            DiffText detail;
            if (history) detail=await session.ShowAsync(revision!.Data,ct);
            else
            {
                var hasLfs=await session.UsesLfsAsync(change!.Path,ct);
                if (ct.IsCancellationRequested) return;
                FilterLfs=hasLfs;
                OnPropertyChanged(nameof(LfsCoverage));
                detail=await Task.Run(()=>session.DiffAsync(change,cached,ct),ct);
            }
            if (ct.IsCancellationRequested) return;
            Text=string.IsNullOrWhiteSpace(detail.Text) ? L.GitDiffEmpty : detail.Text;
            Cropped=detail.Truncated;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (!ct.IsCancellationRequested) Text=L.Error(ex);
        }
        finally { if (!ct.IsCancellationRequested) Loading=false; }
    }

    async Task ReadRuleAsync()
    {
        if (Active is not {} p) return;
        var type = tab==2 ? RuleFile.Ignore : RuleFile.Attributes;
        Rule=null;
        var rule=await Task.Run(()=>GitRules.Inspect(p.Root,type));
        if (Active?.Id != p.Id || !Rules || type!=(tab==2?RuleFile.Ignore:RuleFile.Attributes)) return;
        Rule=rule;
        Propose=!rule.Exists;
        Changed();
    }

    [RelayCommand] public Task CreateRuleAsync() => Run(L.GitCreate,async ct =>
    {
        if (!CanCreate || Active is not {} p || Rule is not {Exists:false} rule) return;
        if (!await Ui.Confirm(L.GitCreate+"  ·  "+rule.Name,L.GitApplyHint+"\n"+p.Root+"\n"+L.GitRuleHint,L.GitCreate,rule.Proposal.Split('\n'))) return;
        await Task.Run(()=> GitRules.Create(p.Root,rule.Kind,true,ct),ct);
        await ReadRuleAsync();
        if (git!=null) await LoadAsync(ct);
        if (Shell.Indexed) await Shell.RefreshAfterWriteAsync(p,ct);
        Shell.Notify(L.Saved);
    });

    [RelayCommand] Task CopyRuleAsync() => Safe(async () =>
    {
        if (Rule!=null) { await Ui.Copy(Rule.Proposal); Shell.Notify(L.Copied); }
    });

    [RelayCommand] public Task StageAsync() => Run(L.GitStage,async ct =>
    {
        if (git is not {} session || Selected is not {CanStage:true} selected || !CanStage) return;
        if (!await Ui.Confirm(L.GitStage,L.GitStageHint,L.GitStage,[selected.Path])) return;
        await session.StageAsync(selected,true,ct);
        await LoadAsync(ct);
    });

    [RelayCommand] public Task CommitAsync() => Run(L.GitCommit,async ct =>
    {
        if (git is not {} session || State is not {} state || !CanCommit) return;
        string msg=Message.Trim();
        if (msg.Length==0) { Shell.Notify(L.GitMessage); return; }
        string? author=null,email=null;
        if(!await session.HasIdentityAsync(ct))
        {
            author=await Ui.Prompt(L.GitAuthorName,L.GitIdentityHint,"",L.Continue);
            if(author==null)return;
            email=await Ui.Prompt(L.GitAuthorEmail,L.GitIdentityHint,"",L.Continue);
            if(email==null)return;
        }
        var identity=author==null?"":"\n"+author+" <"+email+">";
        if (!await Ui.Confirm(L.GitCommit,L.GitCommitHint+"\n\n"+Name+"   ·   "+msg+identity,L.GitCommit,
            state.Changes.Where(x=>x.Staged).Select(x=>x.Index+"    "+x.Path).ToList())) return;
        await session.CommitAsync(state,msg,true,ct,author,email);
        Message="";
        await LoadAsync(ct);
        Shell.Notify(L.GitOperationDone);
    });

    [RelayCommand] public Task TransferAsync(string kind) => Run(kind,async ct =>
    {
        if (git is not {} session || !CanRemote || !Enum.TryParse<RemoteCommand>(kind,out var action) || Active is not {} p) return;
        var plan=await session.PrepareAsync(action,ct);
        var hint=action switch {RemoteCommand.Push=>L.PushHint,RemoteCommand.Pull=>L.PullHint,_=>L.FetchHint};
        if (!await Ui.Confirm(kind,hint,kind,["origin    "+plan.Endpoint,plan.Branch+"    "+plan.Head])) return;
        await session.ExecuteAsync(plan,true,ct);
        await LoadAsync(ct);
        if (action==RemoteCommand.Pull && Shell.Indexed) await Shell.RefreshAfterWriteAsync(p,ct);
        Shell.Notify(L.GitOperationDone);
    });

    [RelayCommand] Task InspectAsync() => Safe(()=>CanInspect ? Shell.GoFileAsync(SelectedPath) : Task.CompletedTask);
    [RelayCommand] Task LargeAsync() => Safe(()=>Shell.GoFilesAsync(new FileQuery(Scope:Scope.Source,MinBytes:Shell.Options.GitLimitMiB*Units.MiB,
        Sort:FileOrder.Size,Descending:true)));

    public override void Leave() { detailRequest?.Cancel(); Loading=false; }
    public void Dispose() { disposed=true; Leave(); detailRequest?.Dispose(); }
}
