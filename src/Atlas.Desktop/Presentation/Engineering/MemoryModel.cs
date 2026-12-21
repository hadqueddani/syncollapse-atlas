using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class MemoryModel(ShellModel shell) : EngineeringPage(shell)
{
    Capture? requested;
    public void Request(Capture capture)=>requested=capture;
    public override Area Area=>Area.Memory;
    public override string Title=>L.MemoryTool;
    int tab;
    MemoryResult? result;
    public MemoryResult? Data=>result;
    public bool Estimates=>tab==0;
    public bool Sessions=>tab==1;
    public bool Simulator=>tab==2;
    public bool Devices=>tab==3;
    public bool ShowDevice=>!Sessions;
    public bool CanEstimate=>Estimates || Simulator;
    public bool CanExport=>Sessions?session!=null:CanEstimate && result!=null;
    public bool HasResult=>Estimates && result!=null;
    public bool Missing=>Estimates && result==null;
    public bool HasData=>HasResult || SimReady || HasSession && !NeedComparison && !NeedObjects;
    public string NoticeLine {get;private set;}="";
    public bool HasNote=>NoticeLine.Length!=0;
    public string ImportLabel=>Sessions?L.MemSessionFile:L.MemInventoryFile;
    public Choice<PlatformProfile>[] DevicesList {get;private set;}=[];
    public CaptureChoice[] Inventories {get;private set;}=[];
    public bool HasInventory=>Inventories.Length>1;
    public FormField[] DeviceFields {get;private set;}=[];
    public FormField[] FormatFields {get;private set;}=[];
    public Choice<PlatformProfile>? Device
    {
        get=>DevicesList.FirstOrDefault(d=>d.Value.Name==Prefs.Device.Name);
        set
        {
            if(Ready && Here && Shell.Idle && value!=null && value.Value.Name!=Prefs.Device.Name)
                _=ChangeDeviceAsync(value.Value);
        }
    }
    public CaptureChoice? Inventory
    {
        get=>Inventories.FirstOrDefault(i=>i.Id==(Hub.Inventory(Prefs.Device)?.Id??0));
        set
        {
            if(Ready && Here && Shell.Idle && value!=null && value.Id!=Inventory?.Id)
                _=SelectInventoryAsync(value.Value);
        }
    }
    protected override Capture? Raw=>Sessions?session?.Capture:Inventory?.Value;

    protected override void Reset()
    {
        tab=0;
        ClearResult();
        ClearSession();
        ResetSimulation();
        Metrics=[];
        DevicesList=[];Inventories=[];DeviceFields=[];FormatFields=[];
        NoticeLine="";
    }
    void ClearResult()
    {
        result=null;rows=[];selected.Clear();simulated=[];
        Distribution=[];type=null;sort=0;chart=0;
        FindValue="";
        Table.Reset();
    }
    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        InitDevices();
        InitSimFields();
        InitSort();
        InitSession();
        var stored=Hub.Estimates;
        if(stored?.Project!=ProjectId || stored.Scanned!=Active?.ScannedUtc ||
            stored.Platform!=Prefs.Device || stored.Inventory?.Id!=Inventory?.Value?.Id || stored.Build?.Id!=MatchingBuild()?.Id)stored=null;
        if(result!=stored)
        {
            ClearResult();
            result=stored;
        }
        if(requested is {} item)
        {
            requested=null;
            if(Hub.Sessions.Any(x=>x.Id==item.Id))
            {
                tab=1;
                await ChooseSession(item,ct);
                return;
            }
        }
        if(Sessions)await LoadSession(ct);
        await Refilter(ct);
    }
    Capture? MatchingBuild()=>Hub.CurrentBuild is {} c && EngineeringWorkspace.IsPlayer(c) && Prefs.Device.Matches(c.Header.Platform)?c:null;
    void InitDevices()
    {
        DevicesList=PlatformProfile.Defaults.Concat(Prefs.Devices).Select(p=>new Choice<PlatformProfile>(p,p.Name)).ToArray();
        Inventories=[new(null,L.MemSource),..Choices(Hub.Inventories.Where(c=>Prefs.Device.Matches(c.Header.Platform)))];
        var d=Prefs.Device;
        string name=PlatformProfile.Defaults.Any(x=>x.Name==d.Name)?d.Name+" · "+T("Custom","Personalizado"):d.Name;
        DeviceFields=[
            new("name",T("Name","Nombre"),name),
            new("target",E.Message("platform"),(int)d.Target,options:PlatformProfile.Defaults.Select(x=>x.Name).ToArray()),
            new("ram","RAM · MiB",FormField.MiB(d.CpuBudget)),
            new("gpu","GPU · MiB",FormField.MiB(d.GpuBudget)),
            new("max",T("Texture limit · px","Límite de textura · px"),d.MaxTexture==0?null:d.MaxTexture),
            new("unified",T("Unified memory","Memoria unificada"),d.Unified)];
        FormatFields=[new("formats",T("Supported texture formats","Formatos de textura admitidos"),string.Join(", ",d.SupportedFormats??[]),
            T("Optional list separated by commas, e.g. BC1, BC7, RGBA32. Empty uses platform guidance.",
              "Lista opcional separada por comas, p. ej. BC1, BC7, RGBA32. Un campo vacío usa la guía de la plataforma."))];
    }
    public Task SelectInventoryAsync(Capture? item)=>Run(L.MemInventory,ct=>Configure(Prefs with {InventoryId=item?.Id??-1},ct));
    public Task ChangeDeviceAsync(PlatformProfile device)=>Run(L.MemPlatform,ct=>
        Configure(Prefs with {Device=device,InventoryId=Prefs.InventoryId>0?0:Prefs.InventoryId},ct));
    async Task Configure(EngineeringPreferences value,CancellationToken ct)
    {
        bool again=result!=null && !Devices;
        await Hub.SaveAsync(value);
        ClearResult();
        Hub.Estimates=null;
        InitDevices();
        if(again)await Calculate(false,ct);
        else await Refilter(ct);
    }
    [RelayCommand] public Task SaveDeviceAsync()=>Run(L.MemSave,async ct=>
    {
        var f=DeviceFields;
        var formats=FormatFields[0].Value.Split([',',';'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var device=new PlatformProfile(f[0].Value,(DeviceFamily)f[1].Index,f[2].Budget,f[3].Budget,f[5].Enabled,
            formats.Length==0?null:formats,f[4].Value==""?0:f[4].Number);
        device.Validate();
        if(formats.Any(x=>TextureCalculator.Format(x)==null))throw new EngineeringException("formatUnknown");
        bool Same(PlatformProfile p)=>p.Name.Equals(device.Name,StringComparison.OrdinalIgnoreCase);
        if(PlatformProfile.Defaults.Any(Same))throw new EngineeringException("profile");
        if(Prefs.Devices.Any(Same) && !await Ui.Confirm(L.MemSave,
            T("Replace this device profile?","¿Sustituir este perfil de dispositivo?")+"  "+device.Name,L.Continue))return;
        var devices=Prefs.Devices.Where(p=>!Same(p)).Append(device).ToArray();
        await Configure(Prefs with {Device=device,Devices=devices},ct);
        Shell.Notify(L.MemDeviceChanged);
    });

    [RelayCommand] public Task ImportMemoryAsync()=>Run(ImportLabel,async ct=>
    {
        var family=Sessions?EvidenceKind.Session:EvidenceKind.Inventory;
        if(await ImportAsync(family,ct) is not {} item)return;
        if(family==EvidenceKind.Session)
        {
            await ChooseSession(item,ct);
            return;
        }
        var target=Prefs.Device.Matches(item.Header.Platform)?Prefs.Device:PlatformProfile.Defaults.FirstOrDefault(x=>x.Matches(item.Header.Platform));
        if(target==null)throw new EngineeringException("platformMismatch");
        tab=0;
        await Configure(Prefs with {InventoryId=item.Id,Device=target},ct);
    });
    [RelayCommand] public Task EstimateAsync()=>Run(L.MemCalculate,ct=>Calculate(true,ct));
    async Task Calculate(bool scan,CancellationToken ct)
    {
        tab=0;
        var project=scan?await RefreshIndex(ct):Active;
        if(project==null || !Here)return;
        var build=await Hub.OpenAsync(MatchingBuild(),ct);
        var data=await Hub.Memory.AnalyzeAsync(project,Prefs.Device,ct,Shell.Progress(),Hub.Inventory(Prefs.Device),build);
        ct.ThrowIfCancellationRequested();
        if(!Here || project.Id!=ProjectId)return;
        ClearResult();
        Hub.Estimates=result=data;
        await Refilter(ct);
    }
    [RelayCommand] public Task ModeAsync(string? name)=>Safe(async()=>
    {
        if(!Here || !Shell.Idle)return;
        tab=name switch{"sessions"=>1,"simulator"=>2,"devices"=>3,_=>0};
        Table.Reset();FindValue="";NoticeLine="";
        if(Sessions && Hub.Session!=null)
        {
            await Run(L.MemObserve,async ct=>{await LoadSession(ct);await Refilter(ct);});
            return;
        }
        if(Devices)InitDevices();
        await RefreshRows();
    });

    protected override async Task Refilter(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        NoticeLine="";
        Metrics=[];
        if(Devices)ProfileSummary();
        else if(Sessions)await SessionRows(ct);
        else if(Simulator)await Simulate(ct);
        else if(result==null)ProfileSummary();
        else await EstimateRows(result,ct);
        ct.ThrowIfCancellationRequested();
        Changed();
    }
    protected override void Select(EvidenceRow? row)
    {
        if(row?.Data is MemoryEstimate estimate)InspectMemory(estimate);
        else if(row?.Data is Scenario s)InspectScenario(s);
        else if(Sessions)InspectSession(row?.Data);
        else ProfileSummary();
    }
    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(Sessions && session is {} timeline)
        {
            var compare=prior;
            var start=From?.Value;var end=To?.Value;
            return options=>EngineeringBook.Session(options,timeline,compare,start,end);
        }
        if(!CanEstimate || result is not {} resultData)return null;
        var scenario=Simulator?simulated:[];
        return options=>EngineeringBook.Estimates(options,resultData,scenario);
    }
    public override IEnumerable<ActionItem> Actions()
    {
        foreach(var a in base.Actions())yield return a;
        if(Active==null)yield break;
        yield return new(L.MemCalculate,EstimateAsync);
        yield return new(ImportLabel,ImportMemoryAsync);
        yield return new(L.MemSimulation,()=>ModeAsync("simulator"));
        yield return new(L.MemSessions,()=>ModeAsync("sessions"));
    }
}
