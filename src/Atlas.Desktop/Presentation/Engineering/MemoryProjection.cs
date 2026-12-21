using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class MemoryModel
{
    public sealed record MemoryChange(string Kind,string Before,string After,string Saving,string Percent,string Count);
    public MemoryChange[] Savings {get;private set;}=[];
    public FormField[] SimFields {get;private set;}=[];
    Scenario[] simulated=[];
    public IReadOnlyList<Scenario> Scenarios=>simulated;
    public bool SimReady=>Simulator && Count!=0 && result!=null;
    public bool EmptySim=>Simulator && !SimReady;
    public bool ShowSettings=>SimReady && SimFields.Length>0;
    bool? simulationLanguage;
    void ResetSimulation()
    {
        foreach(var f in SimFields)f.PropertyChanged-=InputChanged;
        SimFields=[];Savings=[];simulated=[];simulationLanguage=null;
    }
    void InitSimFields()
    {
        if(simulationLanguage==L.Spanish)return;
        var values=SimFields.Select(f=>f.Index).ToArray();
        ResetSimulation();
        simulationLanguage=L.Spanish;
        string keep=L.MemKeep;
        string[] yn=[keep,T("On","Activado"),T("Off","Desactivado")];
        SimFields=[
            new("maximum",T("Max size · px","Máximo · px"),0,options:[keep,"32","64","128","256","512","1024","2048","4096","8192","16384"]),
            new("format",T("Pixel format","Formato de píxel"),0,options:[keep,..TextureCalculator.Formats]),
            new("mips","Mipmaps",0,options:yn),
            new("read","Read / Write",0,options:yn),
            new("load",T("Audio load","Carga de audio"),0,options:[keep,..Enum.GetValues<LoadPolicy>().Skip(1).Select(p=>E.Name(p))]),
            new("channels",T("Channels","Canales"),0,options:[keep,"1","2","4","6","8"]),
            new("frequency",T("Sample rate · Hz","Frecuencia · Hz"),0,options:[keep,"8000","11025","16000","22050","24000","32000","44100","48000","88200","96000"]),
            new("bits","PCM · bit",0,options:[keep,"8","16","24","32","64"])];
        for(int i=0;i<SimFields.Length;i++)
        {
            if(i<values.Length)SimFields[i].Index=values[i];
            SimFields[i].PropertyChanged+=InputChanged;
        }
    }
    void InputChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(!SimReady || Loading || e.PropertyName!=nameof(FormField.Index))return;
        Schedule(85);
    }
    [RelayCommand] void ResetScenario()
    {
        ResetSimulation();InitSimFields();Schedule();
    }
    async Task Simulate(CancellationToken ct)
    {
        if(!SimReady)
        {
            Table.Reset();simulated=[];Savings=[];
            Inspect(L.MemStart,"","Memory",L.MemSimulation,[],[L.MemWhatIf],[Link(L.MemEstimates,"Arrow",()=>ModeAsync("estimates"),true)]);
            return;
        }
        var fields=SimFields;
        int Number(int position)=>fields[position].Index<=0?0:fields[position].Number;
        bool? Switch(int position)=>fields[position].Index switch{1=>true,2=>false,_=>null};
        var options=new Simulation(Number(0),fields[1].Index<=0?"":fields[1].Value,Switch(2),Switch(3),Number(5),Number(6),
            (LoadPolicy)Math.Max(0,fields[4].Index),Number(7));
        var platform=result!.Platform;
        var items=selected.Values.ToArray();
        var e=E;
        var key=Find.Trim();
        var calc=await Task.Run(()=>
        {
            var scenarios=new Scenario[items.Length];
            for(int i=0;i<items.Length;i++)
            {
                ct.ThrowIfCancellationRequested();
                scenarios[i]=MemoryEstimator.Simulate(items[i],platform,options);
            }
            MemoryChange Outcome(string title,Func<MemoryEstimate,long?> get)
            {
                long? a=null,b=null;int n=0;
                foreach(var pair in scenarios)
                {
                    ct.ThrowIfCancellationRequested();
                    if(get(pair.Before) is not long before || get(pair.After) is not long after)continue;
                    n++;a=checked((a??0)+before);b=checked((b??0)+after);
                }
                return new(title,e.Size(a),e.Size(b),e.Delta(a-b),e.Percent(a>0?(a-b)*100d/a:null),n+" / "+items.Length);
            }
            MemoryChange[] summary=[Outcome("RAM",m=>m.Cpu),Outcome("GPU",m=>m.Gpu)];
            var visible=scenarios.Where(s=>Matches(s.Before.Resource.Path,key)).OrderByDescending(s=>s.GpuSaving??s.CpuSaving)
                .ThenBy(x=>x.Before.Resource.Path).ToArray();
            return (scenarios,summary,visible);
        },ct);
        ct.ThrowIfCancellationRequested();
        simulated=calc.scenarios;Savings=calc.summary;
        NoticeLine=(result?.Inventory?.Header.Synthetic==true || result?.Build?.Header.Synthetic==true?E.Message("synthetic")+"  ·  ":"")+L.MemSaving;
        Table.Set(L,L.MemObjects,T("Device","Dispositivo"),"Δ RAM","Δ GPU",calc.visible,s=>
        {
            var r=s.Before.Resource;
            return new(s,Name(r.Path),e.Choices(s.Risks),
                r.Texture!=null?e.Name(s.After.Compatibility):e.Name(r.Type),e.Delta(s.CpuSaving),e.Delta(s.GpuSaving),FileIcon(r.Path));
        });
    }

    void InspectScenario(Scenario s)
    {
        var before=s.Before;var after=s.After;
        var r=before.Resource;
        string Change(long? a,long? b,double? p)=>E.Size(a)+" → "+E.Size(b)+"   ·   "+E.Percent(p);
        List<DetailField> details=[
            new(L.MemBefore,E.Configuration(r)),new(L.MemAfter,E.Configuration(after.Resource),true),
            new("RAM",Change(before.Cpu,after.Cpu,s.CpuPercent)),new("GPU",Change(before.Gpu,after.Gpu,s.GpuPercent)),
            new(L.MemSaved+" · RAM",E.Delta(s.CpuSaving)),new(L.MemSaved+" · GPU",E.Delta(s.GpuSaving)),
            new(L.MemPlatform,after.Profile+(r.Texture!=null?"  ·  "+E.Name(after.Compatibility):"")),
            new(L.MemMethod,E.Message(after.Method)),new(L.MemConfidence,E.Name(after.Confidence))];
        if(after.Decoded.HasValue)details.Add(new(T("Decoded PCM","PCM decodificado"),E.Size(after.Decoded)));
        var notes=s.Risks.Concat(after.Limits).Distinct().Select(E.Message).Append(L.MemWhatIf);
        Inspect(Name(r.Path),r.Path,FileIcon(r.Path),L.MemSimulation,details,notes,FileLinks(r.Path));
    }
}
