using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed class EvidencePair(EvidenceKind kind,string label,CaptureChoice[] items):ObservableObject
{
    public string Label=>label;
    public EvidenceKind Kind=>kind;
    public CaptureChoice[] Choices=>items;
    CaptureChoice a=items[0],b=items[0];
    public CaptureChoice A {get=>a;set{if(value!=null)SetProperty(ref a,value);}}
    public CaptureChoice B {get=>b;set{if(value!=null)SetProperty(ref b,value);}}
    public void Swap()=>(A,B)=(B,A);
    public long? Id(bool left)=>(left?a:b).Value?.Id;
    public void Choose(bool left,VersionEvidence? source)
    {
        long? id=Kind switch
        {
            EvidenceKind.Build=>source?.Build,EvidenceKind.Inventory=>source?.Inventory,
            EvidenceKind.Session=>source?.Memory,_=>source?.Performance
        };
        var item=Choices.FirstOrDefault(c=>c.Id==id)??Choices[0];
        if(left)A=item;else B=item;
    }
}

public sealed partial class DiffModel
{
    public EvidencePair[] Evidences {get;private set;}=[];
    public string? Attachment {get;private set;}
    public string AttachLabel=>Attachment==null?T("Link backup","Vincular respaldo"):
        T("Unlink","Desvincular")+"  ·  "+Attachment[..8];
    public string SaveAsA=>T("Use as A","Usar como A");
    public string SaveAsB=>T("Use as B","Usar como B");
    public string ApplyLabel=>T("Compare evidence","Comparar evidencias");
    public string AttachHint=>T("Associate the exact captures for each version. Atlas cannot verify which revision an imported report measured.",
        "Vincula las capturas de cada versión. Atlas no puede verificar qué revisión midió un informe importado.");
    public string OptionsHint=>T("Changes apply to the next comparison or snapshot.","Los ajustes se aplican a la próxima comparación o instantánea.");
    public string HistoryHint=>T("Include selected evidence B","Vincular evidencias de B");
    [ObservableProperty] bool linkEvidence;
    public string LinkReview=>T("Observed changes are not proof that an edited file caused them.",
        "Los cambios observados no demuestran qué archivo los causó.");

    string EvidenceName(EvidenceKind kind)=>kind switch
    {
        EvidenceKind.Build=>L.BuildTool,EvidenceKind.Session=>L.MemSessions,
        EvidenceKind.Inventory=>L.MemInventory,_=>L.PerformanceTitle
    };

    async Task LoadChoices(CancellationToken ct)
    {
        long project=ProjectId;
        var prior=Selections(true);var next=Selections(false);
        var saved=await Task.Run(()=>Enum.GetValues<EvidenceKind>().Select(k=>
            (Kind:k,Data:Hub.Store.History(project,k))).ToArray(),ct);
        ct.ThrowIfCancellationRequested();
        bool keep=Evidences.Length>0;
        Evidences=[..saved.Select(x=>new EvidencePair(x.Kind,EvidenceName(x.Kind),
            [new(null,T("No association","Sin vínculo")),..Choices(x.Data)]))];
        if(keep)foreach(var pair in Evidences){pair.Choose(true,prior);pair.Choose(false,next);}
        else
        {
            if(a!=null)ApplySource("A",a);
            ApplySource("B",b);
        }
    }

    VersionEvidence Selections(bool left)
    {
        long? Id(EvidenceKind kind)=>Evidences.FirstOrDefault(p=>p.Kind==kind)?.Id(left);
        return new(Id(EvidenceKind.Build),Id(EvidenceKind.Session),Id(EvidenceKind.Performance),Id(EvidenceKind.Inventory));
    }

    void ApplySource(string side,VersionSource selected)
    {
        var picked=snapshots.FirstOrDefault(x=>x.Source==selected)?.Stamp.Evidence;
        foreach(var pair in Evidences)pair.Choose(side=="A",picked);
    }

    [RelayCommand] public Task ApplyEvidenceAsync()=>Run(ApplyLabel,async ct=>
    {
        if(Pair is not {} pair)return;
        linked=await evidence.CompareAsync(pair,Selections(true),Selections(false),ct);
        Shell.DiffAlerts(linked);
        ct.ThrowIfCancellationRequested();
        tab=1;FindValue="";Changed();await Refilter(ct);
    });

    [RelayCommand] Task AttachAsync()=>Safe(async()=>
    {
        Attachment=Attachment==null?await SelectBackup():null;
        OnPropertyChanged(nameof(AttachLabel));
    });
    [RelayCommand] public Task SnapshotAsync()=>Run(CaptureLabel,async ct=>
    {
        if(Active is not {} p)return;
        var name=await Ui.Prompt(CaptureLabel,MetaHint+"\n"+SpaceLabel,DateTime.Now.ToString("yyyy-MM-dd HH:mm"),L.Save);
        if(string.IsNullOrWhiteSpace(name))return;
        var git=await Trust(p,ct);
        var refs=LinkEvidence?Selections(false):null;
        var result=await versions.CaptureAsync(p,name,new(preferences.Count,preferences.MiB),git,ct,
            Shell.Progress(),Attachment,refs,new(preferences.Generated,preferences.VerifyAll));
        await Sources(ct);
        Attachment=null;LinkEvidence=false;
        if(a==null){a=result.Source;ApplySource("A",a);}
        tab=3;FindValue="";Changed();await Refilter(ct);
        Shell.Notify(T("Snapshot saved","Instantánea guardada")+"   ·   "+result.Stamp.Name);
    });

    [RelayCommand] public Task DeleteSnapshotAsync()=>Run(DeleteLabel,async ct=>
    {
        if(Table.Selection?.Data is not SnapshotInfo item || !History)return;
        string[] rows=[$"#{item.Id}  ·  {item.Stamp.Name}   ·   {L.Date(item.Stamp.Utc)}",item.Stamp.Count+" "+L.Files];
        if(!await Ui.Confirm(DeleteLabel,T("This permanently removes the selected metadata. Backups and project files stay on disk.",
            "Se eliminarán estos metadatos de forma permanente. Los respaldos y archivos del proyecto se conservan."),DeleteLabel,rows))return;
        await Hub.Store.RemoveSnapshotsAsync(ProjectId,[item],true,ct);
        if(item.Source==a || item.Source==b)
        {
            if(a==item.Source){a=null;ApplySource("A",new());}
            if(b==item.Source){b=new();ApplySource("B",b);}
            Pair=null;Metrics=[];linked=[];focused=null;
        }
        await Sources(ct);Changed();await Refilter(ct);
    });

    [RelayCommand] void UseSnapshot(string side)
    {
        if(Table.Selection?.Data is SnapshotInfo item)SetSource(side,item.Source);
    }

    async Task GoCapture(Capture capture)
    {
        if(capture.Project!=ProjectId || Shell.Busy)return;
        switch(capture.Header.Family)
        {
            case EvidenceKind.Performance:
                Shell.Section<PerformanceModel>().Request(capture);
                await Shell.NavigateAsync(Area.Performance);
                break;
            case EvidenceKind.Build:
                await Shell.NavigateAsync(Area.Builds);
                if(Shell.Page is BuildModel build)await build.SelectBuildAsync(capture);
                break;
            case EvidenceKind.Session:
                Shell.Section<MemoryModel>().Request(capture);
                await Shell.NavigateAsync(Area.Memory);
                break;
            case EvidenceKind.Inventory:
                await Shell.NavigateAsync(Area.Memory);
                if(Shell.Page is not MemoryModel memory)return;
                if(!Prefs.Device.Matches(capture.Header.Platform))
                {
                    var profile=PlatformProfile.Defaults.FirstOrDefault(x=>x.Matches(capture.Header.Platform));
                    if(profile==null){Shell.Notify(E.Message("projectMismatch"),true);return;}
                    if(!await Ui.Confirm(L.MemPlatform,T("Use the inventory's platform profile?","¿Usar el perfil de plataforma del inventario?"),
                        L.Continue,[profile.Name]))return;
                    await memory.ChangeDeviceAsync(profile);
                }
                await memory.SelectInventoryAsync(capture);
                break;
        }
    }
}
