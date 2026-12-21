using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SmartModel
{
    [RelayCommand] void Inputs(){InspectInputs();Shell.ShowInspector=true;}
    void InspectInputs()
    {
        var fields=new List<DetailField>{new(L.SmartProfile,E.ProfileLabel(Strategy.Name)+"  ·  "+Device.Name,true)};
        var notes=new List<string>();
        if(!Strategy.CleanupOnly)
        {
            string Source(Capture? item)=>item==null?"—":CaptureChoice.Of(item,L).Label;
            fields.Add(new(L.MemInventory,Inventory==null?L.MemSource:Source(Inventory)));
            fields.Add(new(L.BuildTool,Source(Player)));
            if(Baseline!=null)fields.Add(new(L.EngBaseline,Source(Baseline)));
            fields.Add(new("AssetBundles / Addressables",Source(Layout)));
            fields.Add(new(L.MemObserve,Source(Recording)));
            if(Strategy.Includes(Rule.FramePressure))
            {
                fields.Add(new(L.PerformanceTitle,Source(Performance)));
                if(Performance!=null)fields.Add(new(T("Frame budget","Presupuesto por fotograma"),frameBudget.Target+" FPS  ·  "+
                    frameBudget.Milliseconds.ToString("0.###",E.Culture)+" ms"));
                if(frameInput!=null && !Device.Matches(frameInput.Header.Platform))notes.Add(E.Message("platformMismatch"));
            }
            if(Strategy.Includes(Rule.GeometryReview))notes.Add(E.ModelLimit);
            if(Hub.CurrentBuild!=null && !MatchesPlayer(Hub.CurrentBuild) && EngineeringWorkspace.IsPlayer(Hub.CurrentBuild) ||
                Hub.Session!=null && !Device.Matches(Hub.Session.Header.Platform))notes.Add(E.Message("platformMismatch"));
            if(TestInputs)notes.Add(includeTestData?E.Message("syntheticPlan"):T("Synthetic inputs are excluded by default.","Se excluyen por defecto las fuentes sintéticas."));
            if(Inventory==null)
                notes.Add(T("Importer changes require a matching export from Unity → Tools → SYNCOLLAPSE Atlas → Memory → Export imported resources.",
                   "Los cambios de importación requieren un inventario compatible de Unity → Tools → SYNCOLLAPSE Atlas → Memory → Export imported resources."));
        }
        if(batch is {} data)
        {
            fields.Add(new(L.SmartSnapshot,E.Time(data.Utc)));
            fields.Add(new("Git",GitLabel(data.Git)));
            fields.Add(new(L.SmartBackup,E.Yes(data.HasBackup)));
            fields.Add(new(L.MemObjects,data.Memory.Totals.Count.ToString("N0")));
            if(data.Sources is {} sources)
            {
                if(sources.Models is {} models)fields.Add(new("3D",E.SourceCoverage(models)));
                fields.Add(new(L.IntelligenceTitle,sources.Links.ToString("N0")+" · "+T("Read gaps","Lectura parcial")+"  "+sources.ReadGaps));
                fields.Add(new(T("Unresolved loads","Cargas inciertas"),sources.DynamicGaps.ToString("N0")));
            }
        }
        notes.Add(L.SmartImmediate);
        if(!Strategy.CleanupOnly)notes.Add(T("Select the active build and session in their analyzers. Compatible bundle metadata uses the latest imported layout.",
            "Selecciona la compilación y la sesión en sus analizadores. Se usa el último informe de paquetes compatible."));
        List<PageButton> links=[Go(L.BuildTool,Area.Builds),Go(L.MemoryTool,Area.Memory),Go(L.PerformanceTitle,Area.Performance),
            Go(L.IntelligenceTitle,Area.Intelligence),Go(L.VersionControl,Area.VersionControl),Go(L.Backups,Area.Backups)];
        if(Findings && (TestInputs || includeTestData))links.Insert(0,Link(includeTestData?T("Exclude test data","Excluir datos de prueba"):
            T("Include test data · read only","Incluir pruebas · solo lectura"),"Smart",ToggleTestInputsAsync));
        Inspect(L.SmartSignals,Active?.Name??"","Smart",Title,fields,notes,links);
    }
    static readonly OrderMetric[] Measures=[OrderMetric.Source,OrderMetric.Local,OrderMetric.Build,OrderMetric.Cpu,OrderMetric.Gpu];
    string BenefitText(Savings data)
    {
        string result=string.Join("   ·   ",Measures.Where(m=>data.For(m)!=null).Select(m=>E.Name(m)+"  "+E.Delta(data.For(m))));
        return result.Length==0?L.UnknownSaving:result;
    }
    string CurrentSettings(Advice a)
    {
        if(a.ObjectKey!="" && memory.TryGetValue(a.ObjectKey,out var m))return E.Settings(m.Resource);
        if(a.Rule==Rule.Inconsistent)return L.Explain(a.Evidence).Title;
        if(a.Rule==Rule.BuildRegression && Enum.TryParse<BuildMetric>(a.Current,out var kind))return E.Name(kind);
        if(a.Rule==Rule.GitChanges && batch!=null)return GitLabel(batch.Git);
        return a.Current.Length>0?a.Current:a.Evidence;
    }

    void InspectAdvice(Advice a)
    {
        var text=E.RuleText(a.Rule);
        var fields=new List<DetailField>
        {
            new(L.SmartFacts,a.Rule==Rule.Inconsistent?L.Explain(a.Evidence).Title:a.Evidence,true),
            new(L.SmartNext,E.Proposed(a)),
            new(L.SmartRisk+"   /   "+L.MemConfidence,E.Name(a.Risk)+"   /   "+E.Name(a.Confidence)),
            new(L.SmartCurrent,CurrentSettings(a)),
            new(L.Potential,BenefitText(a.Savings)),
            new(L.Cause,text.Cause),
            new(T("Description","Descripción"),text.Description),
            new(L.SmartAction,E.Name(a.Execution)),new(E.Name(OrderMetric.Quality),E.Name(a.Quality)),
            new(E.Name(OrderMetric.Cost),E.Name(a.Cost)),new(L.SmartUndo,E.Undo(a)),
            new(L.MemPlatform,a.Platform),new(L.SmartScore,a.Priority.ToString("0.###",E.Culture))
        };
        if(a.Files.Length>1)fields.Add(new(L.Files+" · "+a.Files.Length,string.Join("\n",a.Files.Take(12))));
        if(a.Dependencies.Length!=0)
            fields.Add(new(L.Dependencies+" · "+a.Dependencies.Length+(a.MoreDependencies?"+":""),string.Join("\n",a.Dependencies.Take(12))));
        fields.Add(new("ID",a.Id));
        var links=new List<PageButton>();
        var notes=new List<string>();
        AddSignalDetails(a,fields,notes,links);
        if(a.Context!=null)notes.Add(E.Message(a.Context));
        if(a.Rule==Rule.Inconsistent)notes.Add(L.Explain(a.Evidence).Fix);
        if(a.Rule==Rule.GitChanges)links.Add(Go(L.VersionControl,Area.VersionControl));
        if(a.Rule==Rule.BackupStatus)links.Add(Go(L.Backups,Area.Backups));
        if(a.Rule is Rule.BuildRegression or Rule.BuildLimit or Rule.DuplicateOutput or Rule.IdenticalBundles or Rule.RepeatedDependency)links.Add(Go(L.BuildTool,Area.Builds));
        if(a.Rule is Rule.MemoryLimit or Rule.SessionGrowth)links.Add(Go(L.MemoryTool,Area.Memory));
        if(a.Rule==Rule.Inconsistent)links.Add(Go(L.Diagnostics,Area.Diagnostics));
        if(a.Files.Length>1)links.Add(Link(L.Files+"  ·  "+a.Files.Length,"List",()=>PickFile(a.Files,false,!a.OutputPath)));
        if(a.Dependencies.Length>0)links.Add(Link(T("Referenced by","Referenciado por")+"  ·  "+a.Dependencies.Length,"Dependencies",()=>PickFile(a.Dependencies,true)));
        if(a.Path.Length>0)links.AddRange(FileLinks(a.Path,!a.OutputPath));
        if(a.Category is "Audio" or "Texture" or "Video")
            links.Add(Go("AssetOptimizer",Area.Optimizer));
        if(Findings)
        {
            links.Add(Link(L.SmartIgnore,"Close",()=>IgnoreAsync(a,false)));
            if(!a.OutputPath && a.Files.Length>0)links.Add(Link(L.SmartExclude,"Folder",()=>IgnoreAsync(a,true)));
        }
        if(a.MoreDependencies)notes.Add(T("First 256 possible consumers. Runtime loaders may add others.",
            "Primeros 256 consumidores posibles. La carga dinámica puede añadir otros."));
        if(text.Next!=E.Proposed(a))notes.Add(text.Next);
        notes.Add(L.SmartScoreHint);
        Inspect(E.FindingTitle(a),a.Path.Length==0?E.Category(a.Category):a.Path,a.Path==""?"Smart":FileIcon(a.Path),
            E.Category(a.Category)+"   ·   "+E.Name(a.Execution),fields,notes,links);
    }

    async Task PickFile(string[] paths,bool graph,bool source=true)
    {
        if(await Ui.Choose(graph?L.Dependencies:L.Files,paths) is not int pick)return;
        var path=paths[pick];
        if(!source || !AssetRules.IsAsset(path)){await Ui.Copy(path);Shell.Notify(L.Copied);return;}
        await At(path,graph);
    }
}
