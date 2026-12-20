using Atlas.Analytics;
using Atlas.Core;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class OverviewModel(ShellModel shell) : SectionModel(shell),IDisposable
{
    CancellationTokenSource? read;
    public override Area Area => Area.Overview;
    public IReadOnlyList<ProjectRow> Recent => Shell.Catalog.Where(p => p.LastOpenedUtc > 0).Take(8).Select(p => new ProjectRow(p,L)).ToList();
    public bool HasRecent => Shell.Catalog.Any(p => p.LastOpenedUtc > 0);
    public IReadOnlyList<ChartRow> Largest {get;private set;}=[];
    public bool HasAssets=>Largest.Count>0;
    public string Cache {get;private set;}="—";
    public string LastBackup {get;private set;}="—";
    public string LastCheck {get;private set;}="—";
    public string LastCheckLabel=>L.T("Last diagnostics","Último diagnóstico");
    public string BackupLabel=>L.T("Latest backup attempt","Último intento de respaldo");
    public string LargestLabel=>L.T("Largest assets","Recursos más grandes");
    public string ShareLabel=>L.T("Share of project storage","Porcentaje del proyecto");
    public string Unavailable=>L.T("No record","Sin registro");

    public override async Task EnterAsync()
    {
        read?.Cancel(); read?.Dispose(); read=new();
        var ct=read.Token;
        Largest=[];
        LastBackup=LastCheck=Cache="—";
        Changed();
        if (Active is not {} p) return;
        try
        {
            var values=await Task.Run(()=>
            {
                var backup=Shell.Db.HistoryOf(p.Id,["full","incremental"],limit:1).FirstOrDefault();
                var check=Shell.Db.LastCheck(p.Id,DiagnosticService.Problems);
                var last=Shell.Db.History(p.Id,1).FirstOrDefault();
                var largest=last==null ? [] : Shell.Db.Files(p.Id,new(Scope:Scope.Assets,Sort:FileOrder.Size,Descending:true,
                    Limit:5,HideMetadata:true),ct).Items;
                return (backup,check,last,largest);
            },ct);
            if(ct.IsCancellationRequested || Active?.Id!=p.Id) return;
            LastBackup=values.backup is {} op ? new BackupRow(op,L).Status+"   ·   "+L.Date(op.Utc):Unavailable;
            LastCheck=values.check==0 ? Unavailable:L.Date(values.check);
            Cache=values.last==null ? L.Unscanned:Units.Size(values.last.Generated);
            Largest=values.largest.Select((x,i)=>new ChartRow(x.Path,x.Bytes,1,p.TotalBytes,
                new(Folder:x.Folder,Search:x.Path),i,x.Path)).ToList();
            Changed();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    [RelayCommand] Task SelectAsync(ProjectRow row) => Safe(() => Shell.SelectAsync(row.Data.Id));
    [RelayCommand] Task OpenFileAsync(ChartRow row)=>Safe(()=>Shell.GoFileAsync(row.Title));
    [RelayCommand] Task CheckAsync()=>Safe(()=>Shell.NavigateAsync(Area.Diagnostics));
    [RelayCommand] Task BackupsAsync()=>Safe(()=>Shell.NavigateAsync(Area.Backups));
    [RelayCommand] Task GeneratedAsync()=>Safe(()=>Shell.GoFilesAsync(new(Scope:Scope.Generated,Sort:FileOrder.Size,Descending:true)));
    public override void Leave() => read?.Cancel();
    public void Dispose() { Leave(); read?.Dispose(); }
}
