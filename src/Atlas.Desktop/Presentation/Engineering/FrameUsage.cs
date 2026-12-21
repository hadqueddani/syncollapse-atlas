using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public abstract partial class EngineeringPage
{
    protected PageButton SceneLink(FrameVisit visit)=>Link(T("Related scene assets","Recursos de la escena"),"Intelligence",async()=>
    {
        if(!Here || visit.Project!=ProjectId)return;
        Shell.Section<IntelligenceModel>().Request(visit);
        await Shell.NavigateAsync(Area.Intelligence);
    });

    protected PageButton BackToFrame(FrameVisit visit)=>Link(T("Open frame","Abrir fotograma")+" #"+visit.Number,"Performance",async()=>
    {
        if(!Here || visit.Project!=ProjectId)return;
        var capture=await Task.Run(()=>visit.Resolve(Hub.Store,visit.Project));
        if(!Here || visit.Project!=ProjectId)return;
        Shell.Section<PerformanceModel>().Request(capture,visit.Index);
        await Shell.NavigateAsync(Area.Performance);
    });
}

public sealed partial class IntelligenceModel
{
    FrameVisit? locate;
    public FrameResources? Related {get;private set;}
    public bool VisitMode=>Scenes && Related!=null;
    public bool SessionMode=>Scenes && Related==null;
    public string ShowAllLabel=>T("All sessions","Todas las sesiones");
    public string VisitTitle=>Related is not {} related?"":"#"+related.Visit.Number+"  ·  "+related.Visit.Scene+
        "  ·  "+T("Session","Sesión")+" #"+related.Visit.Session;
    public string VisitHint=>T("One scene visit. Observations may precede or follow this frame. Dependencies can be indirect. Presence alone cannot explain frame time.",
        "Una visita a la escena. Las observaciones pueden ser anteriores o posteriores a este fotograma. Una dependencia puede ser indirecta. Su presencia no explica por sí sola el tiempo de fotograma.");
    public void Request(FrameVisit target){locate=target;request=null;}
    [RelayCommand] Task AllSessionsAsync()
    {
        Related=null;
        FindValue="";
        Changed();
        return RefreshRows();
    }

    string VisitEvidence(SceneAsset item)=>item.Historical?T("Historical","Histórico"):item.Direct?
        (item.Witness.Inferred?T("Key match","Por clave"):T("Recorded","Registrado")):
        T("Link","Vínculo")+" · "+item.Depth;

    void ShowVisit(FrameResources resources,string key)
    {
        var rows=resources.Assets.Where(x=>Matches(x.Asset.Path,key) || Matches(x.Witness.Asset.Path,key) ||
            Matches(x.Asset.Guid,key)).ToArray();
        Table.Set(L,T("Scene assets","Recursos de escena"),T("Evidence","Evidencia"),L.EngSize,T("Confidence","Confianza"),rows,x=>
            new(x,x.Asset.File.Name,x.Via?.Source.Path??x.Asset.File.Folder,VisitEvidence(x),E.Size(x.Asset.File.Bytes),
                E.Usage(x.Confidence),FileIcon(x.Asset.Path)),emptyLabel:key!=""?null:T("No event in this visit resolves to an indexed asset.",
                    "Ningún evento en esta visita corresponde a un recurso del índice."));
        Hint=(resources.Limited?T("Partial list. ","Lista parcial. "):"")+T("Scene observations and links. Frame time has multiple possible causes.",
            "Observaciones y vínculos de escena. El tiempo de fotograma puede tener varias causas.");
    }
}
