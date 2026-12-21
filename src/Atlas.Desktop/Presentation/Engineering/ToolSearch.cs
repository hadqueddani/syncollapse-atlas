using Atlas.Engineering;

namespace Atlas.Desktop;

public sealed partial class ShellModel
{
    public string SearchHelp=>Page==Models || Page==Media?
        L.T("Filter here. Start with > to search all of Atlas.","Filtra aquí. Escribe > al principio para buscar en todo Atlas."):
        L.T("Find a project, asset, tool, recording, snapshot or rule.",
            "Busca un proyecto, recurso, herramienta, sesión, instantánea o regla.");

    static string ToolName(Area area)=>area switch
    {
        Area.Performance=>"Performance Analyzer", Area.Intelligence=>"Asset Intelligence", Area.Diff=>"Project Diff",
        Area.Automation=>"Automation Engine", Area.Models=>"Mesh Optimizer", _=>""
    };
    string ToolCaption(Navigation route)
    {
        var name=ToolName(route.Area);
        if(name=="")return route.Hint;
        var title=name.StartsWith(route.Title,StringComparison.OrdinalIgnoreCase)?name:route.Title+"   ·   "+name;
        return title+"    Ctrl+Shift+"+(Array.IndexOf(accelerators,route.Area)+1);
    }
    bool MatchTool(Navigation item,string text)
    {
        bool Match(string label)=>label.Contains(text,StringComparison.OrdinalIgnoreCase);
        if(Match(item.Title) || Match(item.Area.ToString()) || Match(ToolName(item.Area)))return true;
        return item.Area switch
        {
            Area.Performance=>Match("Analizador de rendimiento"),
            Area.Intelligence=>Match("Uso de recursos"),
            Area.Diff=>Match("Comparar proyectos"),
            Area.Automation=>Match("Motor de automatización"),
            Area.Models=>Match("Optimizador de mallas") || Match("Modelos 3D") || Match("3D models"),
            _=>false
        };
    }

    // Only lightweight persisted titles are searched. Captures, geometry and graph contents
    // are loaded through the original module when the user actually opens a result.
    async Task AddToolResults(List<ActionItem> matches,string text,CancellationToken ct)
    {
        if(Active is not {} project || Engineering==null || text.Length<2)return;
        var store=Engineering.Store;
        var words=L;
        bool Match(string name)=>name.Contains(text,StringComparison.OrdinalIgnoreCase);
        var hits=await Task.Run(()=>
        {
            var choices=new List<ActionItem>();
            long id=project.Id;
            int found=0;
            for(int offset=0;offset<2000 && found<10;offset+=100)
            {
                ct.ThrowIfCancellationRequested();
                var page=store.History(id,EvidenceKind.Performance,100,offset);
                foreach(var capture in page)
                {
                    string caption=CaptureChoice.Of(capture,words).Label;
                    string scene=capture.Header.Device?.Scene??"";
                    if(!Match(caption) && !Match(scene))continue;
                    if(!caption.Contains(scene,StringComparison.OrdinalIgnoreCase))caption+="   ·   "+scene;
                    choices.Add(new(words.PerformanceTitle+"    "+caption,async()=>
                    {
                        var perf=Section<PerformanceModel>();
                        if(perf.Connected)
                        {
                            Notify(words.T("Disconnect the live session to inspect an earlier recording.",
                                "Desconecta la sesión en vivo para abrir una captura anterior."));return;
                        }
                        perf.Request(capture);
                        await NavigateAsync(Area.Performance);
                    }));
                    if(++found==10)break;
                }
                if(page.Count<100)break;
            }
            foreach(var saved in store.Snapshots(id,ct).Where(s=>Match(s.Stamp.Name) ||
                Match("#"+s.Id) || Match(s.Stamp.Commit)).Take(10))
            {
                choices.Add(new(words.DiffTitle+"    #"+saved.Id+"   "+saved.Stamp.Name+"   ·   "+words.Date(saved.Stamp.Utc),async()=>
                {
                    await NavigateAsync(Area.Diff);
                    var diff=Section<DiffModel>();
                    if(Page==diff && Active?.Id==id)diff.ShowSnapshot(saved);
                }));
            }
            ct.ThrowIfCancellationRequested();
            foreach(var entry in store.Rules(id).Entries.Where(x=>Match(RuleTemplates.Caption(x.Rule,words.Spanish)) ||
                Match(x.Rule.Name)).Take(10))
            {
                var title=RuleTemplates.Caption(entry.Rule,words.Spanish);
                choices.Add(new(words.AutomationTitle+"    "+title+"   ·   "+words.E.Name(entry.Rule.When),async()=>
                {
                    await NavigateAsync(Area.Automation);
                    var auto=Section<AutomationModel>();
                    if(Page==auto && Active?.Id==id)await auto.ShowRuleAsync(entry.Rule.Id);
                }));
            }
            return choices;
        },ct);
        ct.ThrowIfCancellationRequested();
        if(Active?.Id==project.Id)matches.AddRange(hits);
    }
}

public sealed partial class DiffModel
{
    internal void ShowSnapshot(SnapshotInfo saved)
    {
        if(!Here || !snapshots.Contains(saved)){Shell.Notify(L.EngChanged);return;}
        if(b==saved.Source)SetSource("B",new());
        SetSource("A",saved.Source);
        Tab=3;
    }
}

public sealed partial class AutomationModel
{
    internal async Task ShowRuleAsync(string id)
    {
        if(!Here || !Ready)return;
        if(Draft!=null)
        {
            Shell.Notify(T("Finish the current draft before opening another rule.",
                "Termina el borrador actual antes de abrir otra regla."));
            return;
        }
        if(!Rules.Entries.Any(x=>x.Rule.Id==id)){Shell.Notify(L.EngChanged);return;}
        Review=[];Focus=null;tab=0;filter=null;selectId=id;FindValue="";
        SetFilters();
        await RefreshRows();
    }
}
