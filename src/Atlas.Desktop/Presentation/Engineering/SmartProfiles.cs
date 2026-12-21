using Atlas.Engineering;
using Atlas.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SmartModel
{
    int profilePanel;
    bool profileDirty;
    IEnumerable<FormField> ProfileFields()=>ThresholdFields.Concat(LimitFields).Concat(WeightFields).Concat(RuleFields);
    void ChangedDraft(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(!Profiles || Loading || !Here)return;
        profileDirty=true;
        InspectProfile();
    }
    public FormField[] ThresholdFields {get;private set;}=[];
    public FormField[] LimitFields {get;private set;}=[];
    public FormField[] RuleFields {get;private set;}=[];
    public FormField[] WeightFields {get;private set;}=[];
    public Choice<OptimizationProfile>[] ProfileOptions {get;private set;}=[];
    public bool Thresholds=>profilePanel==0;
    public bool Weights=>profilePanel==1;
    public bool Rules=>profilePanel==2;
    public bool Restrictions=>profilePanel==3;
    public Choice<OptimizationProfile>? Profile
    {
        get=>ProfileOptions.FirstOrDefault(p=>p.Value.Name==Strategy.Name);
        set
        {
            if(Ready && Here && Shell.Idle && value!=null && value.Value.Name!=Strategy.Name)_=ChooseProfileAsync(value.Value);
        }
    }
    [RelayCommand] void ProfilePanel(string? key)
    {
        profilePanel=key switch{"weights"=>1,"rules"=>2,"limits"=>3,_=>0};
        Changed();
    }

    void InitProfiles()
    {
        foreach(var f in ProfileFields())f.PropertyChanged-=ChangedDraft;
        profileDirty=false;
        var p=Strategy;
        ProfileOptions=OptimizationProfile.Defaults.Concat(Prefs.Strategies)
            .Select(x=>new Choice<OptimizationProfile>(x,E.ProfileLabel(x.Name))).ToArray();
        string name=IsPreset(p)?E.ProfileLabel(p.Name)+" · "+T("Copy","Copia"):p.Name;
        ThresholdFields=[
            new("name",T("Name","Nombre"),name),
            new("target",E.Message("platform"),(int)p.Platform,options:PlatformProfile.Defaults.Select(d=>d.Name).ToArray()),
            new("size",T("Maximum texture · px","Textura máxima · px"),p.TextureLimit.ToString(),options:["32","64","128","256","512","1024","2048","4096","8192","16384"]),
            new("format",T("Texture format","Formato de textura"),p.TextureFormat,options:TextureCalculator.Formats),
            new("audio",T("Audio threshold · MiB","Umbral de audio · MiB"),p.AudioMiB),
            new("music",T("Long audio · s","Audio largo · s"),p.MusicSeconds),
            new("frequency",T("Sampling rate · Hz","Frecuencia · Hz"),p.SampleRate),
            new("width",T("Video width · px","Ancho de vídeo · px"),p.VideoWidth),
            new("height",T("Video height · px","Alto de vídeo · px"),p.VideoHeight),
            new("rate",T("Video bitrate · Mb/s","Bitrate de vídeo · Mb/s"),p.VideoMbps),
            new("mesh",T("Mesh vertices","Vértices de malla"),p.Vertices),
            new("shader",T("Shader variants","Variantes de shader"),p.Variants),
            new("growth",T("Build growth per item · KiB","Crecimiento por recurso · KiB"),p.RegressionKiB)];
        LimitFields=[
            new("timing",T("Protect timing-sensitive audio","Proteger sincronización del audio"),p.ProtectTiming,
                T("Keep all audio changes manual. Known music and critical clips always require manual review.",
                  "Mantén manuales todos los cambios de audio. La música identificada y los clips críticos siempre requieren revisión manual.")),
            new("unused",T("Include possible unused files","Incluir posibles recursos sin uso"),p.IncludeOrphans,
                T("Missing static references are weak evidence. Assets are never deleted by this rule.",
                  "La ausencia de referencias estáticas es un indicio débil. Esta regla nunca elimina recursos.")),
            new("cleanup",T("Generated files only","Solo archivos generados"),p.CleanupOnly,
                T("Limit analysis to eligible shader caches, logs and intermediate files.",
                  "Limita el análisis a cachés de shaders, registros y archivos intermedios permitidos.")),
            new("quality",T("Protect quality","Proteger calidad"),p.PreserveQuality,
                T("Require manual work for suggestions with a possible quality cost.",
                  "Reserva para revisión manual las propuestas con posible pérdida de calidad."))];
        var w=p.Ranking;
        int[] weights=[w.Source,w.Local,w.Build,w.Cpu,w.Gpu,w.Cost,w.Quality,w.Risk,w.Confidence];
        WeightFields=weights.Select((value,i)=>new FormField(((OrderMetric)(i+1)).ToString(),E.Name((OrderMetric)(i+1)),value)).ToArray();
        RuleFields=Enum.GetValues<Rule>().Select(r=>new FormField(r.ToString(),E.Name(r),p.Disabled?.Contains(r)!=true)).ToArray();
        foreach(var field in ProfileFields())field.PropertyChanged+=ChangedDraft;
    }
    static bool IsPreset(OptimizationProfile profile)=>OptimizationProfile.Defaults.Any(x=>x.Name.Equals(profile.Name,StringComparison.OrdinalIgnoreCase));
    public Task ChooseProfileAsync(OptimizationProfile selected)=>Run(L.SmartProfile,async ct=>
    {
        if(profileDirty && Profiles && !await Ui.Confirm(L.SmartProfile,T("Discard unsaved profile edits?","¿Descartar los cambios del perfil sin guardar?"),L.Continue))
        {
            OnPropertyChanged(nameof(Profile));return;
        }
        var item=ProfileOptions.Single(p=>p.Value.Name==selected.Name).Value;
        await Hub.SaveAsync(Prefs with {Strategy=item});
        ClearBatch();ClearFiltersCore();InitProfiles();
        await Refilter(ct);
    });
    OptimizationProfile Edited()
    {
        var f=ThresholdFields;
        var l=LimitFields;
        int[] w=WeightFields.Select(x=>x.Number).ToArray();
        var disabled=RuleFields.Where(x=>!x.Enabled).Select(x=>Enum.Parse<Rule>(x.Key)).ToArray();
        var profile=new OptimizationProfile(f[0].Value,(DeviceFamily)f[1].Index,f[2].Number,f[3].Value,f[4].Number,
            f[5].Number,f[6].Number,f[7].Number,f[8].Number,f[9].Number,f[10].Number,f[11].Number,f[12].Number,
            l[0].Enabled,l[1].Enabled,l[2].Enabled,l[3].Enabled,new(w[0],w[1],w[2],w[3],w[4],w[5],w[6],w[7],w[8]),disabled);
        return profile.Validate();
    }
    async Task SaveProfile(OptimizationProfile value,CancellationToken ct)
    {
        if(IsPreset(value))
        {
            string copy=E.ProfileLabel(value.Name)+" · "+T("Copy","Copia");
            if(await Ui.Prompt(L.SmartSave,L.SmartSaveHint,copy,L.SmartSave) is not string name)return;
            value=(value with {Name=name.Trim()}).Validate();
            if(IsPreset(value))throw new EngineeringException("profile");
        }
        bool Same(OptimizationProfile x)=>x.Name.Equals(value.Name,StringComparison.OrdinalIgnoreCase);
        if(Prefs.Strategies.Any(Same) && !await Ui.Confirm(L.SmartSave,T("Replace profile?","¿Sustituir el perfil?")+"   "+value.Name,L.Continue))return;
        await Hub.SaveAsync(Prefs with {Strategy=value,Strategies=Prefs.Strategies.Where(p=>!Same(p)).Append(value).ToArray()});
        ClearBatch();ClearFiltersCore();InitProfiles();
        await Refilter(ct);
        Shell.Notify(L.SmartSaved);
    }
    [RelayCommand] public Task SaveProfileAsync()=>Run(L.SmartSave,ct=>SaveProfile(Edited(),ct));
    [RelayCommand] public Task ReadProfileAsync()=>Run(L.SmartProfileRead,async ct=>
    {
        if(await Ui.File(L.SmartProfileRead,["*.json"]) is not string file)return;
        var data=await Task.Run(()=>OptimizationProfile.Import(file),ct);
        if(!await Ui.Confirm(L.SmartProfileRead,data.Name+"   ·   "+E.Name(data.Platform)+"\n"+L.SmartImmediate,L.Continue))return;
        tab=2;profilePanel=0;
        await SaveProfile(data,ct);
    });
    [RelayCommand] public Task WriteProfileAsync()=>Run(L.SmartProfileWrite,async ct=>
    {
        if(Active is not {} p || await Ui.Folder(L.SmartProfileWrite) is not string target)return;
        var data=Profiles?Edited():Strategy;
        var path=await Task.Run(()=>{SafeFileSystem.Separate(p.Root,target);return data.Export(target);},ct);
        Shell.Notify(L.SmartProfileWrite+"   ·   "+path,true);
    });

    void InspectProfile()
    {
        if(ThresholdFields.Length<7 || LimitFields.Length<4)return;
        var f=ThresholdFields;
        var platform=f[1].Index>=0 && f[1].Index<PlatformProfile.Defaults.Length?(DeviceFamily)f[1].Index:Strategy.Platform;
        var device=Prefs.Device.Target==platform?Prefs.Device:PlatformProfile.Defaults.Single(p=>p.Target==platform);
        var draft=Strategy with {CleanupOnly=LimitFields[2].Enabled,IncludeOrphans=LimitFields[1].Enabled,
            Disabled=RuleFields.Where(r=>!r.Enabled).Select(r=>Enum.Parse<Rule>(r.Key)).ToArray()};
        string name=profileDirty?f[0].Value:E.ProfileLabel(Strategy.Name);
        string title=profileDirty?T("Unsaved profile","Perfil sin guardar"):L.SmartProfile;
        Inspect(name,E.Name(platform),"Settings",title,[
            new(L.SmartActiveRules,Enum.GetValues<Rule>().Count(draft.Includes)+" / "+RuleFields.Length,true),
            new(L.MemPlatform,device.Name),new(L.SmartThresholds,f[2].Value+" px  ·  "+f[3].Value+"  ·  "+f[6].Value+" Hz"),
            new(L.SmartLimits,string.Join("\n",LimitFields.Where(f=>f.Enabled).Select(f=>f.Title)))],
            [L.SmartScoreHint,L.SmartSaveHint],[Go(L.MemBudget,Area.Memory),Go(L.EngBudget,Area.Builds)]);
    }
}
