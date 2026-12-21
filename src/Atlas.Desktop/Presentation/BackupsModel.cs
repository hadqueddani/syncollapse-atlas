using Atlas.Backups;
using Atlas.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record BackupRow(OperationRecord Record,Words L)
{
    public string Kind => Record.Type switch
    {
        "full"=>L.FullBackup, "incremental"=>L.Incremental, "external"=>L.ExternalBackup,
        "restore"=>L.RestoreAll, "restore-file"=>L.RestoreFile,_=>Record.Type
    };
    public string Status => Record.Status switch
    {
        "verified"=>L.Verified, "restored"=>L.Restored, "interrupted"=>L.Interrupted, "cancelled"=>L.Cancelled,
        "damaged"=>L.Damaged, "failed"=>L.Failed, _=>L.Working
    };
    public string When=>L.Date(Record.Utc);
    public string Size=>Record.Status is "verified" or "restored" || Record.Bytes>0 ? Units.Size(Record.Bytes) : "—";
    public bool Complete=>Record.Status is "verified" or "restored";
    public bool IsRestore=>Record.Type is "restore" or "restore-file";
    public string Icon=>!Complete ? "Warning" : IsRestore ? "Folder" : "Check";
    public string Key=>Record.Key;
    public string Path=>Record.Location;
}

public sealed record BackupFileRow(BackupItem Item)
{
    public string Size=>Units.Size(Item.Size);
    public string Kind=>AssetRules.Classify(Item.Path).ToString();
}

public sealed partial class BackupsModel(ShellModel shell,BackupService service):SectionModel(shell), IDisposable
{
    const int LogLimit=100, Limit=150;
    long project=-1;
    bool suspend,disposed;
    int logOffset,offset;
    long total;
    int generation;
    BackupBrowser? browser;
    CancellationTokenSource? read,query;
    public override Area Area=>Area.Backups;
    public override object Inspector=>this;
    public ArchiveInfo? Info=>browser?.Info;
    public bool External {get;private set;}
    public bool InProject=>!External && Shell.HasProject;
    public bool HasLog=>Records.Count>0;
    public bool HasSelection=>Selected!=null;
    public bool Earlier=>logOffset>0;
    public bool Later{get;private set;}
    public bool Paging=>Earlier || Later;
    public bool CanVerify=>Selected?.Record.CanVerify==true;
    public bool IsRestore=>Selected?.IsRestore==true;
    public bool CanShow=>Selected?.Complete==true;
    public bool CanRegister=>Selected?.Record is {Type:"restore", Status:"restored"};
    public bool HasManifest=>Info!=null && Selected?.Record.Status=="verified";
    public bool CanRestoreFile=>HasManifest && File!=null;
    public bool HasFile=>File!=null;
    public bool HasReadError=>!string.IsNullOrEmpty(ReadError);
    public bool HasPacks=>Info?.RequiredPacks.Count>0;
    public bool IsProblem=>Selected is {Complete:false};
    public bool CanBack=>offset>0;
    public bool CanNext=>offset+Files.Count<total;
    public bool FilePaging=>total>Limit;
    public string FailureHint=>IsRestore ? L.RestoreProblem : L.BackupProblem;
    public string VerifyText=>Selected?.Complete==true ? L.Verify : L.RetryVerify;
    public string? Place=>Selected?.Path;
    public string ManifestSize=>Info==null ? "—":Units.Size(Info.Bytes);
    public string PackSize=>Info==null ? "—":Units.Size(Info.ArchiveBytes);
    public string Format=>Info?.Options.Incremental==true ? L.Incremental : L.FullBackup;
    public string Created=>L.Date(Info?.Utc??0);
    public string Referenced=>Info==null ? "" : string.Join('\n',Info.RequiredPacks);
    public string FileRange=>total==0 ? L.NoMatch : $"{offset+1:N0}–{offset+Files.Count:N0} / {total:N0}";
    public string Summary=>Info==null ? "" : $"{Info.ProjectName}   ·   {L.FileQuantity(Info.Files)}   ·   {Units.Size(Info.Bytes)}";
    public IReadOnlyList<BackupRow> Records {get;private set;}=[];
    public IReadOnlyList<BackupFileRow> Files {get;private set;}=[];
    [ObservableProperty] private BackupRow? selected;
    [ObservableProperty] private BackupFileRow? file;
    [ObservableProperty] private string search="";
    [ObservableProperty] private bool caches;
    [ObservableProperty] private bool includeGit=true;
    [ObservableProperty] private string destination="";
    [ObservableProperty] private bool loading;
    [ObservableProperty] private string readError="";

    public override Task EnterAsync()
    {
        if (project!=(Active?.Id??0))
        {
            logOffset=0;
            External=Active==null;
            project=Active?.Id??0;
        }
        Destination=Shell.Options.BackupRoot;
        Caches=Shell.Options.IncludeGenerated;
        return ReloadAsync(Selected?.Key);
    }

    public override Task RefreshAsync()=>EnterAsync();

    async Task ReloadAsync(string? select=null)
    {
        int version=++generation;
        long id=External ? 0 : Active?.Id??0;
        int skip=logOffset;
        var rows=await Task.Run(()=>Shell.Db.HistoryOf(id,["full","incremental","external","restore","restore-file"],skip,LogLimit+1));
        if (disposed || version!=generation) return;
        Later=rows.Count>LogLimit;
        suspend=true;
        Selected=null;
        Records=rows.Take(LogLimit).Select(r=>new BackupRow(r,L)).ToArray();
        OnPropertyChanged(nameof(Records));
        Selected=Records.FirstOrDefault(r=>r.Key==select) ?? Records.FirstOrDefault();
        Changed();
        suspend=false;
        await InspectAsync();
    }

    [RelayCommand] public Task HistoryAsync(string scope)=>Safe(()=>
    {
        logOffset=0;
        External=scope=="external" || Active==null;
        return ReloadAsync();
    });

    [RelayCommand] Task MoreHistoryAsync(string direction)=>Safe(()=>
    {
        logOffset=Math.Max(0,logOffset+(direction=="+"?LogLimit:-LogLimit));
        return ReloadAsync();
    });

    partial void OnSelectedChanged(BackupRow? value) { if (!suspend && Shell.Page==this) _=Safe(InspectAsync); }
    partial void OnSearchChanged(string value) { if (!suspend && Shell.Page==this) { offset=0; _=Safe(()=>FilterAsync(true)); } }
    partial void OnFileChanged(BackupFileRow? value)
    {
        OnPropertyChanged(nameof(CanRestoreFile));
        OnPropertyChanged(nameof(HasFile));
    }

    async Task InspectAsync()
    {
        read?.Cancel(); read?.Dispose(); read=new();
        query?.Cancel();
        var ct=read.Token;
        suspend=true;
        browser=null;
        Files=[];
        offset=0;
        total=0;
        File=null;
        Search=ReadError="";
        Changed();
        suspend=false;
        Loading=false;
        if (Selected is not { Record.Status:"verified" } row || Shell.Page!=this) return;
        Loading=true;
        try
        {
            var data=await service.BrowseAsync(row.Key,ct);
            if (ct.IsCancellationRequested || Selected!=row) return;
            browser=data;
            await FilterAsync(false);
        }
        catch(OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { if (!ct.IsCancellationRequested) ReadError=L.Error(ex); }
        finally { if (!ct.IsCancellationRequested) { Loading=false; Changed(); } }
    }

    async Task FilterAsync(bool delay)
    {
        query?.Cancel(); query?.Dispose(); query=new();
        var ct=query.Token;
        if (browser is not {} data) return;
        string search=Search.Trim();
        int skip=offset;
        try
        {
            if (delay) await Task.Delay(200,ct);
            var page=await Task.Run(()=>data.Files(search,skip,Limit,ct),ct);
            if (ct.IsCancellationRequested) return;
            total=page.Total;
            File=null;
            Files=page.Items.Select(x=>new BackupFileRow(x)).ToArray();
            OnPropertyChanged(nameof(Files));
            File=Files.FirstOrDefault();
            Changed();
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
    }

    [RelayCommand] Task MoreFilesAsync(string direction)=>Safe(()=>
    {
        offset=Math.Max(0,offset+(direction=="+" ? Limit:-Limit));
        return FilterAsync(false);
    });

    [RelayCommand] public Task ChooseAsync()=>Safe(async ()=>
    {
        var target=await Ui.Folder(L.BackupFolder,Destination);
        if (target==null) return;
        Destination=target;
        Shell.SaveOptions(Shell.Options with { BackupRoot=target });
    });

    [RelayCommand] public Task CreateAsync(string kind)=>Run(kind=="delta"?L.Incremental:L.FullBackup,async ct=>
    {
        if (Active is not {} p) return;
        var folder=Destination;
        if (string.IsNullOrWhiteSpace(folder)) folder=await Ui.Folder(L.BackupFolder);
        if (folder==null) return;
        var options=new BackupOptions(kind=="delta",Caches,IncludeGit);
        string title=options.Incremental?L.Incremental:L.FullBackup;
        string hint=string.Join("\n",options.Incremental?L.DeltaHint:L.FullHint,
            Caches?L.AllCaches:L.BackupExclusion,IncludeGit?L.AllGit:L.SkipGit,L.Unencrypted);
        if (!await Ui.Confirm(title,hint,title,[p.Root,folder])) return;
        Destination=folder;
        Shell.SaveOptions(Shell.Options with { BackupRoot=folder,IncludeGenerated=Caches });
        External=false;
        logOffset=0;
        string? select=null;
        try
        {
            var result=await service.CreateAsync(p,folder,options,ct,Shell.Progress());
            if(result.Status=="verified")Shell.Signal(p.Id,Atlas.Engineering.AutomationEvent.BackupFinished);
            select=result.Key;
            Shell.Notify($"{L.BackupDone}   ·   {L.FileQuantity(result.Count)}   ·   {Units.Size(result.Bytes)}");
        }
        finally { await ReloadAsync(select); }
    });

    [RelayCommand] public Task OpenBackupAsync()=>Run(L.Verify,async ct=>
    {
        var path=await Ui.File(L.BackupFile,["*.atlas"]);
        if (path==null || !await Ui.Confirm(L.BackupFile,L.ExternalSafety,L.Verify,[path])) return;
        External=true;
        logOffset=0;
        string? select=null;
        try
        {
            var result=await service.ImportAsync(path,ct,Shell.Progress());
            select=result.Key;
            Shell.Notify(L.BackupDone);
        }
        finally { await ReloadAsync(select); }
    });

    [RelayCommand] public Task VerifyAsync()=>Run(L.Verify,async ct=>
    {
        if (Selected is not {} row || !row.Record.CanVerify) return;
        try
        {
            await service.VerifyAsync(row.Key,ct,Shell.Progress());
            Shell.Notify(L.BackupDone);
        }
        finally { await ReloadAsync(row.Key); }
    });

    [RelayCommand] public Task RestoreAsync(string kind)=>Run(L.Restore,async ct=>
    {
        if (Selected is not {} row || !HasManifest || Info is not {} info) return;
        if (kind=="file" && File==null) return;
        var target=kind=="file" ? File!.Item : null;
        string title=target==null ? L.RestoreAll : L.RestoreFile;
        string? parent=await Ui.Folder(L.RestoreNew);
        if (parent==null) return;
        string suggested=target==null ? info.ProjectName+" - "+L.RestoreSuffix : RelativePath.Name(target.Path);
        var name=await Ui.Prompt(title,L.RestoreName+"\n"+parent,suggested,L.Continue);
        if (name==null) return;
        string output=RelativePath.Resolve(parent,RelativePath.ValidateName(name));
        if (!await Ui.Confirm(title,L.RestoreSafety+"\n"+L.NoOverwrite,L.Restore,
            [row.Path, target?.Path??Summary,output])) return;
        string? select=null;
        logOffset=0;
        try
        {
            var result=await service.RestoreAsync(row.Key,parent,name,target?.Path,true,ct,Shell.Progress());
            select=result.Key;
            Shell.Notify(L.RestoreDone);
        }
        finally { await ReloadAsync(select); }
    });

    [RelayCommand] public Task RegisterAsync()=>Run(L.AddProject,async ct=>
    {
        if (CanRegister && Place is {} path)
        {
            var added=await Task.Run(()=>Shell.Manager.Register(path),ct);
            await Shell.SelectAsync(added.Id,Area.Overview);
        }
    });
    [RelayCommand] Task ShowAsync()=>Safe(()=>
    {
        if (Place is {} path)
        {
            if (Selected?.Record.Type=="restore") Shell.Native.ShowFolder(path);
            else Shell.Native.Reveal(System.IO.Path.GetDirectoryName(path)!,System.IO.Path.GetFileName(path));
        }
        return Task.CompletedTask;
    });

    public override void Leave()
    {
        read?.Cancel(); query?.Cancel(); browser=null; Loading=false;
        generation++;
    }
    public void Dispose() { disposed=true; Leave(); read?.Dispose(); query?.Dispose(); }
}
