using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class IntelligenceModel
{
    void FillOptions()
    {
        string List(IEnumerable<string>? items)=>string.Join(" | ",items??[]);
        OptionsFields=[
            new("roots",T("Custom entry points","Puntos de entrada"),List(options.Roots),"Assets/Data/* | Assets/Story/*.json"),
            new("exclude",T("Excluded from candidates","Excluir de candidatos"),List(options.Exclude),"Assets/QA/* | Assets/DLC/*"),
            new("loaders",T("Loader = path template","Cargador = plantilla"),List(options.Loaders?.Select(x=>x.Method+"="+x.Pattern)),
                "Voice.Find=Assets/VO/{key}.wav"),
            new("external",T("External keys","Claves externas"),List(options.External),"packs/config.json"),
            new("symbols",T("Compilation symbols","Símbolos de compilación"),List(options.Symbols),"UNITY_STANDALONE_WIN | USE_AUDIO"),
            new("platform",T("Assembly platform","Plataforma de ensamblado"),options.Platform,"WindowsStandalone64 · Editor · Android · iOS"),
            new("sessions",T("Captures per type","Capturas por tipo"),options.SessionCount,"0 – 100")
        ];
    }
    [RelayCommand] Task ApplyRulesAsync()=>Safe(async()=>
    {
        if(!Here || OptionsFields.Length!=7)return;
        string[] Entries(int id)=>OptionsFields[id].Value.Split('|',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        var rules=Entries(2).Select(x=>
        {
            var parts=x.Split('=',2,StringSplitOptions.TrimEntries);
            if(parts.Length!=2)throw new EngineeringException("profile");
            return new LoaderRule(parts[0],parts[1]);
        }).ToArray();
        var next=new UsageOptions(Entries(0),Entries(1),rules,Entries(4),Entries(3),OptionsFields[5].Value,OptionsFields[6].Number);
        var id=ProjectId;
        await Task.Run(()=>{next.Check();Hub.Store.SavePreference(id,OptionsKey,next);});
        if(!Here || ProjectId!=id)return;
        options=next;
        await AnalyzeAsync();
    });
    [RelayCommand] Task ImportUsageAsync()=>Run(ImportTitle,async ct=>
    {
        if(!Here || Active is not {} p)return;
        var values=new[]{L.PerformanceTitle,L.MemoryTool,L.BuildTool};
        if(await Ui.Choose(ImportTitle,values) is not int selection)return;
        var progress=Shell.Progress();
        if(selection==0)
        {
            string[] files=await Ui.Files(values[0],["*.json"]);
            if(files.Length==0 || !await Ui.Confirm(ImportTitle,T("Import session evidence for ","Importar sesiones para ")+p.Name+"?",L.Continue,files))return;
            foreach(var file in files)await captures.ImportAsync(p,file,ct,progress);
        }
        else if(await ImportAsync(selection==1?EvidenceKind.Session:EvidenceKind.Build,ct)==null)return;
        rebuilding=true;
        try
        {
            p=await RefreshIndex(ct);
            tab=selection==2?0:2;FindValue="";
            await Populate(p,ct,progress);
        }
        finally{rebuilding=false;Changed();}
    });

    [RelayCommand] public Task MeasureModelsAsync()=>Run(MeasureLabel,async ct=>
    {
        if(!Here || Graph is not {} graph)return;
        var result=await geometry.SurveyAsync(Hub.Store,graph,ct,Shell.Progress());
        ct.ThrowIfCancellationRequested();
        if(!Here || Graph!=graph)return;
        ModelCosts=result;
        tab=6;
        FindValue="";
        await Refilter(ct);
    });

    [RelayCommand] public Task SimilaritiesAsync()=>FindMatches(true);
    [RelayCommand] public Task IdenticalAsync()=>FindMatches(false);
    Task FindMatches(bool perceptual)=>Run(PairLabel,async ct=>
    {
        if(!Here || Graph==null || Active is not {} p)return;
        var caps=Capabilities.Native();
        if(perceptual)
        {
            string configured=Shell.Options.ConverterExecutable;
            caps=Shell.Media.Engine.Tools!=null && configured=="" && Shell.Media.Engine.Tools.Bundled?Shell.Media.Engine:
                await Task.Run(()=>discovery.SelectAsync(configured,ct),ct);
        }
        var result=await similarity.FindAsync(p,Shell.Options,caps,perceptual,ct,Shell.Progress(),force:!perceptual);
        ct.ThrowIfCancellationRequested();
        if(!Here)return;
        MatchesFound=result;tab=3;FindValue="";
        await Refilter(ct);
    });

    [RelayCommand] public Task QuarantineAsync()=>Review([..picked.Order(StringComparer.Ordinal)]);
    string LeaseHelp=>T("With Unity open, go to Tools → SYNCOLLAPSE Atlas → Optimization → Coordinate asset quarantine… and verify the matching code within two minutes.",
        "Con Unity abierto, entra en Tools → SYNCOLLAPSE Atlas → Optimization → Coordinate asset quarantine… y verifica el código en dos minutos.");
    Task Review(string[] paths)=>Run(L.Review,async ct=>
    {
        if(!Here || paths.Length==0 || Graph is not {} graph || Active is not {} p)return;
        if(!await Ui.Confirm(L.Review,T("Recheck references and create a verified local backup of each pair before review?",
            "¿Volver a comprobar referencias y crear una copia local verificada de cada par antes de la revisión?"),L.Continue,
            paths.SelectMany(x=>new[]{x,x+".meta"}).ToArray()))return;
        var git=await Task.Run(()=>Shell.Section<VersionControlModel>().ReviewedSession(p),ct);
        ActionRecord? job=null;
        try
        {
            job=await Hub.Executor.PrepareAssetsAsync(p,graph,paths,git,ct,Shell.Progress());
            var plan=job.Plan;
            var review=plan.AssetReview!;
            var warning=E.EvidenceLimit+"\n"+T("Unknown loads","Cargas sin resolver")+"  "+review.DynamicGaps+"\n"+
                T("Local backup verified","Copia local verificada")+"  ·  "+E.Size(job.BackedUp)+"\n"+
                T("Remove the listed pairs from the project? Missing dependencies can break scenes and builds. The vault retains a copy of every file.",
                    "¿Retirar los pares indicados del proyecto? Pueden romperse escenas y compilaciones. El almacén conservará una copia de cada archivo.")+
                "\n"+LeaseHelp;
            string[] details=[..plan.Steps.Select(s=>s.Path+"   ·   "+Units.Size(s.Signature!.Size)),
                ..review.Related.Select(x=>T("Linked, retained","Relacionado, se conserva")+"   ·   "+x)];
            if(!await Ui.Confirm(T("Asset quarantine","Cuarentena de recursos"),warning,T("Quarantine","Poner en cuarentena"),details))
            {
                await Task.Run(()=>Hub.Executor.Cancel(p,plan.Id));return;
            }
            if(!Here || Active?.Id!=p.Id)throw new EngineeringException("stale");
            var current=Shell.Db.Get(p.Id)??throw new EngineeringException("stale");
            await Shell.BeforeChangesAsync(p,plan.Steps.Select(x=>x.Path),ct);
            await Hub.Executor.ApplyLocalAsync(current,plan.Id,plan.Id,git,ct,Shell.Progress());
            Shell.Notify(T("Moved to quarantine. Restore from History.","En cuarentena. Puedes restaurar desde Historial."));
        }
        finally{await AfterAction(p,job!=null);}
    });

    Task Recover(JournalItem item)=>Run(L.Restore,async ct=>
    {
        if(!Here || Active is not {} p)return;
        string? only=null;
        if(item.Paths.Length>1)
        {
            var index=await Ui.Choose(L.Restore,[T("All pairs","Todos los pares"),..item.Paths]);
            if(index==null)return;
            if(index>0)only=item.Paths[index.Value-1];
        }
        var paths=item.Paths.Where(x=>only==null || only==x).SelectMany(x=>new[]{x,x+".meta"}).ToArray();
        if(!await Ui.Confirm(L.Restore,T("Restore the original paths and GUIDs? A conflicting file blocks this operation.",
            "¿Restaurar las rutas y GUID originales? Un archivo en conflicto bloqueará la recuperación.")+"\n"+LeaseHelp,L.Restore,paths))return;
        try
        {
            Shell.SuppressWrites(p,paths);
            await Hub.Executor.RestoreAsync(p,item.Summary.Id,true,ct,only,Shell.Progress());
            Shell.Notify(T("Recovery verified.","Recuperación verificada."));
        }
        finally{await AfterAction(p,true);}
    });
    async Task AfterAction(Project p,bool history)
    {
        if(!Here || Active?.Id!=p.Id)return;
        Hub.Estimates=null;
        Reset();
        if(history)tab=4;
        await Shell.SelectAsync(p.Id);
    }
}
