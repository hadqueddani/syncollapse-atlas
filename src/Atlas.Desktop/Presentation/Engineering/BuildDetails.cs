using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class BuildModel
{
    protected override void Select(EvidenceRow? row)
    {
        if(view is not {} data)return;
        var core=new List<PageButton>();
        switch(row?.Data)
        {
            case Contribution c:
                InspectItem(data,c);break;
            case Branch branch:
                Inspect(Name(branch.Path),branch.Path,"Folder",L.EngHierarchy,
                    [new(L.EngSize,E.Size(branch.Bytes),true),new(L.Files,branch.Count.ToString("N0"))],
                    links:[Link(L.Folder,"Arrow",()=>Activate(row),true)]);break;
            case Used asset:
                var chain=asset.Scene.Chain(asset.Path);
                Inspect(Name(asset.Path),asset.Path,FileIcon(asset.Path),L.EngScene,
                    [new(L.EngPacked,E.Size(asset.Bytes),true),new(L.EngScope,asset.Common?L.EngShared:L.EngExclusive),
                     new(T("Usage reported by Unity","Uso registrado por Unity"),E.Yes(asset.Reported)),
                     new(T("Reference chain","Cadena de referencias"),chain.Length>0?string.Join("\n→ ",chain):"—")],
                    [T("A path through AssetDatabase describes static references. Runtime loaders may add other resources.",
                        "Una cadena de AssetDatabase refleja referencias estáticas. La carga dinámica puede añadir otros recursos.")],FileLinks(asset.Path));
                break;
            case Capture item:
                PlotIndex=Array.FindIndex(Plot,p=>p.Data is Capture cap && cap.Id==item.Id);
                OnPropertyChanged(nameof(PlotIndex));
                core.Add(Link(L.EngUse,"Open",()=>SelectBuildAsync(item),true));
                if(item.Id!=view.Capture.Id && item.Id!=baseline)core.Add(Link(L.EngAddBaseline,"Compare",()=>SelectBaseAsync(item.Id)));
                Inspect(item.Header.Label,E.Source(item.Header.Origin),"Builds",L.EngHistory,Summary(item),
                    item.Header.Synthetic?[E.Message("synthetic")]:[],core);
                break;
            case ResourceChange change:
                var value=change.After??change.Before!;
                Inspect(Name(change.Path),change.Path,FileIcon(change.Path),E.Name(change.Kind),
                    [new(L.EngChange,E.Delta(change.Delta)+"   ·   "+E.Percent(change.Percent),true),
                     new(T("Earlier path","Ruta previa"),change.Before?.Path??"—"),
                     new(T("Before","Antes"),E.Size(change.Before?.Bytes)),new(T("After","Después"),E.Size(change.After?.Bytes)),
                     new(L.EngCategory,E.Name(value.Category)),new("GUID",value.Guid.Length>0?value.Guid:"—"),
                     new(T("Containers","Contenedores"),string.Join(", ",value.Containers))],
                    [E.Choices(comparisons[changeIndex].Warnings),T("Size changes do not identify the cause. Check configuration, content and dependencies.",
                        "La diferencia de tamaño no identifica la causa. Revisa ajustes, contenido y dependencias.")],FileLinks(change.Path,comparisons[changeIndex].Metric==BuildMetric.Packed).Append(Smart()));
                break;
            case CatChange cat:
                Inspect(E.Name(cat.Type),E.Name(metric),"Storage",L.EngDiff,[new(L.EngChange,E.Delta(cat.Delta),true)],
                    links:[Link(L.EngChanges,"List",()=>{DeltaBar(new("","",0,cat.Type));return Task.CompletedTask;})]);break;
            case LinkChange change:
                Inspect(Name(change.Target),change.Target,"Dependencies",E.Name(change.Added?ChangeKind.Added:ChangeKind.Removed),
                    [new(T("Referrer","Referente"),change.Path),new(T("Destination","Destino"),change.Target)],
                    links:FileLinks(change.Path));break;
            default:InspectData(data);break;
        }
    }
    PageButton Smart()=>Link(RecommendationsTitle,"Smart",RecommendAsync);
    IEnumerable<DetailField> Summary(Capture c)
    {
        var h=c.Header;
        yield return new(L.EngOutput,E.Size(h.OutputBytes),true);
        yield return new(E.Message("platform"),E.Source(h.Platform));
        yield return new("Unity",E.Source(h.Unity));
        yield return new(h.Origin=="Folder"?T("Inspected","Inspección"):T("Recorded","Registro"),E.Time(h.Utc));
        yield return new(L.EngTime,E.Duration(h.DurationMs));
        yield return new(E.Message("configuration"),E.Source(h.Configuration));
        if(h.Options!="")yield return new(E.Message("options"),h.Options);
        if(h.Result!="")yield return new(L.EngStatus,h.Result);
        if(h.BuildId!="")yield return new("ID",h.BuildId);
        yield return new(T("Installed","Instalado"),E.Size(h.InstalledBytes));
        yield return new(T("Download","Descarga"),E.Size(h.DownloadBytes));
        yield return new(T("Report issues","Incidencias del informe"),c.Issues.ToString("N0"));
    }
    [RelayCommand] public void InspectReport()
    {
        if(view!=null)InspectData(view);
        Shell.ShowInspector=true;
    }
    void InspectData(BuildView data)
    {
        List<PageButton> links=[Smart()];
        if(OperatingSystem.IsWindows())links.Add(Link(WindowsBuildTitle,"Builds",BuildWindowsAsync));
        if(data.Steps.Length>0)
            links.Add(Link(L.EngSteps,"List",()=>ShowSteps(data)));
        links.Add(Link(L.EngCheckLimit,"Settings",()=>ModeAsync("budget")));
        var notes=new List<string>{L.EngBuildEmpty};
        if(data.Header.Synthetic)notes.Insert(0,E.Message("synthetic"));
        if(data.Scope==BuildScope.Partial)notes.Add(E.Message("coverageMismatch"));
        if(data.MissingPacked)notes.Insert(0,E.Message("packedUnavailable"));
        Inspect(data.Header.Label,E.Name(data.Scope),"Builds",Title,Summary(data.Capture),notes,links);
    }
    async Task ShowSteps(BuildView data)
    {
        var rows=data.Steps.OrderByDescending(x=>x.DurationMs).Select(s=>E.Duration(s.DurationMs)+"   ·   "+s.Path).ToArray();
        if(await Ui.Choose(L.EngSteps,rows) is int i)
            Inspect(L.EngSteps,data.Header.Label,"List",Title,[new(T("Reported step","Paso registrado"),rows[i])],
                [T("Build steps may nest. Their durations overlap.","Los pasos pueden estar anidados. Sus duraciones se solapan.")],
                [Link(L.Back,"Back",()=>{InspectData(data);return Task.CompletedTask;})]);
    }
    void InspectItem(BuildView data,Contribution c)
    {
        var details=new List<DetailField>{new(E.Name(metric),E.Size(c.Bytes)+"   ·   "+c.Bytes.ToString("N0")+" B",true),
            new(L.EngCategory,E.Name(c.Category))};
        List<string> notes=[];
        var links=FileLinks(c.Path,metric==BuildMetric.Packed).ToList();
        if(data.LocalFolder && metric==BuildMetric.Output)
            links.Insert(0,Link(L.Reveal,"Folder",()=>Run(L.Reveal,async ct=>
            {
                var root=await Hub.Builds.LocateOutputAsync(data,c,ct);
                ct.ThrowIfCancellationRequested();
                if(Here && view==data)Shell.Native.Reveal(root,c.Path);
            })));
        if(metric==BuildMetric.Packed)
        {
            details.Add(new(L.EngSource,E.Size(c.SourceBytes)));
            details.Add(new(T("Imported","Importado"),E.Size(c.ImportedBytes)));
            details.Add(new(T("Uncompressed / packed","Sin comprimir / empaquetado"),c.Compression is double ratio?ratio.ToString("0.00")+"×":"—"));
            if(c.Containers.Length>0)details.Add(new(T("Containers","Contenedores"),string.Join(" · ",c.Containers)));
            if(c.Guid.Length>0)details.Add(new("GUID",c.Guid));
            if(c.Variants!=null)details.Add(new(T("Shader variants","Variantes de shader"),c.Variants.Value.ToString("N0")));
            if(data.Dependencies.TryGetValue(c.Path,out var paths))
                links.Add(Link(L.Dependencies+"  ·  "+paths.Length,"List",()=>Paths(paths)));
            notes.Add(T("Packed bytes come from reported entries for this asset. Source size alone cannot determine the compression ratio.",
                "Los bytes empaquetados proceden de los registros del recurso. El tamaño fuente no basta para calcular la compresión."));
        }
        if(metric==BuildMetric.Bundles)
        {
            var layout=data.Layout;
            details.Add(new(T("Delivery","Distribución"),E.Name(c.Location)));
            details.Add(new(L.EngGroup,c.Group.Length==0?"—":c.Group));
            var members=layout.Members.GetValueOrDefault(c.Path)??[];
            var shared=members.Where(p=>layout.SharedMembers.ContainsKey(p)).ToArray();
            var requires=layout.Dependencies.GetValueOrDefault(c.Path)??[];
            var related=layout.Redundant.FirstOrDefault(g=>g.Contains(c.Path))??[];
            var similar=layout.SameContents.FirstOrDefault(g=>g.Contains(c.Path))??[];
            details.Add(new(T("Listed members","Miembros registrados"),members.Length.ToString("N0")));
            details.Add(new(L.EngShared,shared.Length.ToString("N0")));
            if(members.Length>0)links.Add(Link(L.EngChanges,"Assets",()=>Paths(members)));
            if(shared.Length>0)links.Add(Link(L.EngShared,"Dependencies",()=>Paths(shared)));
            if(requires.Length>0)details.Add(new(L.Dependencies,string.Join("\n",requires.Take(30))));
            if(requires.Any(layout.External.Contains))notes.Add(E.RuleText(Rule.ExternalDependency).Description);
            if(related.Length>0)details.Add(new(E.Name(Rule.IdenticalBundles),string.Join("\n",related)));
            if(similar.Length>0)details.Add(new(T("Same membership","Mismos miembros"),string.Join("\n",similar)));
            notes.Add(T("Remote and unknown delivery sizes are not included in installed size.",
                "Los paquetes remotos o de entrega desconocida quedan fuera del tamaño instalado."));
        }
        if(metric==BuildMetric.Output)notes.Add(T("An output file can contain multiple assets. Its path does not identify the sources.",
            "Un archivo de salida puede agrupar varios recursos. Su ruta no identifica los originales."));
        if(c.Role!="")details.Add(new(T("Role","Función"),c.Role));
        if(c.Fingerprint!="")details.Add(new(T("Fingerprint","Huella"),c.Fingerprint));
        if(data.Header.Synthetic)notes.Insert(0,E.Message("synthetic"));
        links.Add(Smart());
        Inspect(Name(c.Path),c.Path,metric==BuildMetric.Bundles?"Builds":FileIcon(c.Path),L.EngAsset,details,notes,links);
    }
    async Task Paths(string[] files)
    {
        if(await Ui.Choose(L.Dependencies,files) is int pick)await At(files[pick],true);
    }

    protected override Task Activate(EvidenceRow row)
    {
        if(row.Data is Capture capture)return SelectBuildAsync(capture);
        if(row.Data is Branch dir){folder=dir.Path;FindValue="";return RefreshRows();}
        return base.Activate(row);
    }

    void BuildBudgetFields()
    {
        var budget=Prefs.Budget;
        GeneralLimits=[
            new("output",L.EngOutput+" · MiB",FormField.MiB(budget.Output)),
            new("file",T("Single file","Archivo individual")+" · MiB",FormField.MiB(budget.File)),
            new("growth",T("Maximum growth","Crecimiento máximo")+" · %",budget.GrowthPercent),
            new("bundle","AssetBundle · MiB",FormField.MiB(budget.Bundle))];
        CategoryLimits=Enum.GetValues<BuildCategory>().Select(c=>new FormField(c.ToString(),E.Name(c),
            FormField.MiB(budget.Categories?.TryGetValue(c,out var value)==true?value:null))).ToArray();
    }

    void BudgetInspector()
    {
        Inspect(L.EngBudget,view?.Header.Label??"","Storage",Title,
            warnings.Select(w=>new DetailField(E.Message(w.Code),LimitText(w),true)).Take(40),
            [L.EngBudgetHint],warnings.Length>40?[Link(L.EngWarnings,"Warning",WarningsAsync)]:[]);
    }
    string LimitText(BuildLimit w)
    {
        string label=w.Category.HasValue?E.Name(w.Category.Value):w.Path;
        string text=w.Code=="buildGrowth"?E.Percent(w.Value)+" > "+E.Percent(w.Limit):
            E.Size((long)w.Value)+" > "+E.Size((long)w.Limit);
        return (label.Length>0?label+"\n":"")+text;
    }
    [RelayCommand] public Task WarningsAsync()=>Safe(async()=>
    {
        if(await Ui.Choose(L.EngWarnings,warnings.Select(w=>E.Message(w.Code)+"  ·  "+LimitText(w).Replace('\n',' ')).ToArray()) is not int pick)return;
        var item=warnings[pick];
        if(view==null || item.Category==null && item.Path==""){await ModeAsync("budget");return;}
        metric=item.Category!=null?view.Preferred:view.Layout.Bundles.Any(b=>b.Path==item.Path)?BuildMetric.Bundles:BuildMetric.Output;
        tab=0;display=1;folder="";FindValue=item.Path;category=item.Category;group=null;
        await RefreshRows();
    });
    [RelayCommand] public Task SaveLimitsAsync()=>Run(L.EngSave,async ct=>
    {
        var categories=CategoryLimits.Where(x=>x.Budget.HasValue).ToDictionary(c=>Enum.Parse<BuildCategory>(c.Key),c=>c.Budget!.Value);
        var b=new BuildBudget(GeneralLimits[0].Budget,GeneralLimits[1].Budget,GeneralLimits[2].Optional,GeneralLimits[3].Budget,categories);
        b.Validate();
        await Hub.SaveAsync(Prefs with {Budget=b});
        await CalculateWarnings(ct);
        BudgetInspector();
        Changed();
        Shell.Notify(L.EngBudgetsSaved);
    });
}
