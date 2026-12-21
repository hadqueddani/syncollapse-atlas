using Atlas.Core;
using Atlas.Engineering;

namespace Atlas.Desktop;

public sealed partial class IntelligenceModel
{
    static UsageNode? NodeOf(object data)=>data switch
    {
        UsageNode n=>n,SceneAsset s=>s.Asset,ShapeRow s=>s.Node,TraceRow t=>t.Target,UsageObservation o=>o.Asset,UsageOverlap r=>r.Asset,_=>null
    };
    protected override Task Activate(EvidenceRow row)=>NodeOf(row.Data) is {} node && (!Relations || node!=focus)?
        Follow(node):base.Activate(row);

    protected override void Select(EvidenceRow? row)
    {
        if(row?.Data is JournalItem entry)
        {
            var status=entry.Summary.State;
            List<PageButton> links=[];
            if(status is ActionState.Applied or ActionState.PartlyRestored or ActionState.NeedsReview or ActionState.Interrupted)
                links.Add(Link(L.Restore,"Backups",()=>Recover(entry),true));
            if(entry.Bytes>0)links.Add(Link(T("Verified directory","Carpeta verificada"),"Folder",()=>
            {
                Shell.Native.ShowFolder(Hub.Executor.RecoveryFolder(entry.Summary.Id));return Task.CompletedTask;
            }));
            Inspect(Name(entry.Paths[0]),E.Time(entry.Summary.Utc),"History",L.EngHistory,
                [new(L.EngStatus,E.Name(status)),new(L.EngSize,E.Size(entry.Bytes)),new("ID",entry.Summary.Id)],
                [entry.Issue==""?"":E.Message(entry.Issue),..entry.Paths.Select(x=>x+"  +  .meta")],links);
            return;
        }
        if(row?.Data is SkippedMatch skip)
        {
            Inspect(Name(skip.Path),skip.Path,FileIcon(skip.Path),PairLabel,[],
                [skip.Reason=="silence"?T("Silent clip","Clip en silencio"):L.MediaError(skip.Reason)],FileLinks(skip.Path));
            return;
        }
        if(row?.Data is SimilarityHit hit && Graph is {} graph)
        {
            var a=graph.Find(hit.A)!;var b=graph.Find(hit.B)!;
            Inspect(E.Usage(hit.Kind),hit.A+"  ↔  "+hit.B,FileIcon(hit.A),PairLabel,
                [new("A",hit.DetailA),new("B",hit.DetailB),new(T("Similarity","Similitud"),E.Percent(hit.Score*100),true),
                 new(T("Different GUIDs","GUID distintos"),hit.GuidA=="" || hit.GuidB==""?"—":E.Yes(hit.DifferentGuids)),
                 new("GUID A",hit.GuidA),new("GUID B",hit.GuidB),new("SHA-256",hit.Hash==""?"—":hit.Hash)],
                [E.SimilarityLimit,T("Review both importers and incoming links before making changes.","Revisa los dos importadores y las referencias antes de hacer cambios.")],
                [Link("A · "+RouteLabel,"Intelligence",()=>Follow(a)),Link("B · "+RouteLabel,"Intelligence",()=>Follow(b)),
                 Link("A · "+L.OpenInAssets,"Assets",()=>At(hit.A,false)),Link("B · "+L.OpenInAssets,"Assets",()=>At(hit.B,false))]);
            return;
        }
        if(row==null || NodeOf(row.Data) is not {} n)
        {
            if(Relations && focus!=null)InspectNode(focus,null);
            else Inspect(Title,"",ToolIcon,L.Inspector,[],[DisplayHint,E.EvidenceLimit]);
            return;
        }
        InspectNode(n,row.Data);
    }

    void InspectNode(UsageNode n,object? context)
    {
        var e=E;
        List<DetailField> fields=[new(L.EngStatus,e.Usage(n.State),true),new(TypeTitle,e.Usage(n.Reason)),
            new(T("In / out","Entra / sale"),LinkCount(n))];
        List<string> notes=[];
        List<PageButton> links=[];
        if(context is SceneAsset asset && Related is {} related)
        {
            var witness=asset.Witness;
            fields.InsertRange(0,[new(T("Scene","Escena"),related.Visit.Scene),new(TypeTitle,VisitEvidence(asset)),
                new(T("Certainty","Certeza"),e.Usage(asset.Confidence))]);
            fields.Add(new(T("Source event","Evento de origen"),witness.Asset.Path));
            fields.Add(new(T("Event sample","Muestra del evento"),witness.Index.ToString("N0")));
            if(asset.Via is {} via)
            {
                fields.Add(new(T("Linked from","Vínculo desde"),via.Source.Path));
                fields.Add(new(T("Evidence type","Tipo de evidencia"),e.Usage(via.Evidence.Signal)));
            }
            notes.Add(VisitHint);
            if(witness.Index>related.Visit.Index)
                notes.Add(T("The source event occurred after the selected frame.","El evento de origen se registró después del fotograma seleccionado."));
            links.Add(BackToFrame(related.Visit));
        }
        if(context is ShapeRow shape)
        {
            if(shape.Model?.Shape is {} mesh)
            {
                fields.InsertRange(0,[new(L.MTriangles,mesh.Triangles.ToString("N0"),true),
                    new(L.MVertices,mesh.Vertices.ToString("N0")),new(L.MBuffers,e.Size(mesh.BufferBytes))]);
                fields.Add(new(L.MParts,mesh.Parts.ToString("N0")));
                if(mesh.ReadOnlyReason is {} reason)notes.Add(L.MediaError(reason));
                notes.Add(e.BufferScope);
            }
            else notes.Add(shape.Model?.Error is {} error?L.MediaError(error):ModelHint);
        }
        if(context is TraceRow row)
        {
            var proof=row.Proof;
            fields.Insert(0,new(e.Usage(proof.Signal),proof.Detail));
            fields.Insert(1,new(T("Confidence","Confianza"),e.Usage(proof.Confidence)));
            if(proof.Line>0)fields.Add(new(T("Line","Línea"),proof.Line.ToString()));
            if(proof.FileId!=null)fields.Add(new("fileID",proof.FileId.ToString()!));
            if(proof.Constraint!="")fields.Add(new(T("Condition","Condición"),proof.Constraint));
            if(proof.Session!=null)fields.Add(new(T("Session","Sesión"),"#"+proof.Session+" · "+proof.Scene));
        }
        if(context is UsageObservation o)
        {
            fields.Insert(0,new(T("Scene","Escena"),o.Scene));
            fields.Add(new(T("Session","Sesión"),"#"+o.Capture.Id+" · "+e.Time(o.Capture.Header.Utc)));
            fields.Add(new(T("Sample","Muestra"),o.Index.ToString("N0")));
            if(o.Historical)notes.Add(e.Usage(UsageSignal.Historical));
            links.Add(Link(o.Capture.Header.Family==EvidenceKind.Performance?L.PerformanceTitle:L.MemoryTool,"Performance",
                async()=>
                {
                    if(o.Capture.Header.Family==EvidenceKind.Performance)
                    {
                        Shell.Section<PerformanceModel>().Request(o.Capture,o.Index);
                        await Shell.NavigateAsync(Area.Performance);
                    }
                    else
                    {
                        Shell.Section<MemoryModel>().Request(o.Capture);
                        await Shell.NavigateAsync(Area.Memory);
                    }
                }));
        }
        if(context is UsageOverlap overlap)
        {
            fields.Add(new("A",overlap.Left?T("Observed","Observado"):"—"));
            fields.Add(new("B",overlap.Right?T("Observed","Observado"):"—"));
        }
        fields.Add(new("GUID",n.Guid==""?"—":n.Guid));
        fields.Add(new(L.EngSize,n.External?"—":e.Size(n.File.Bytes)));
        fields.Add(new(T("Reachable","Alcanzable"),e.Yes(n.Reachable)));
        if(n.Reachable)fields.Add(new(T("Shared","Compartido"),e.Yes(n.Shared)));
        if(n.Cycle>0)fields.Add(new(e.Usage(UsageSignal.Cycle),"#"+n.Cycle));
        if(n.Assembly!="")fields.Add(new(T("Assembly","Ensamblado"),n.Assembly));
        if(!string.IsNullOrWhiteSpace(n.Source.EditorType))fields.Add(new("Unity",n.Source.EditorType));
        if(n.Gap || n.State is UsageState.PotentiallyUnused or UsageState.UnresolvedUsage)notes.Add(e.EvidenceLimit);
        if(n.State==UsageState.MissingReference)notes.Add(T("Check package and external content before diagnosing a broken link.",
            "Comprueba paquetes y contenido externo antes de diagnosticar una referencia rota."));
        if(n.Observed)notes.Add(T("Object presence is scoped to an observation. Residence does not establish how often a resource is used.",
            "La presencia del objeto corresponde a una observación. Estar en memoria no indica frecuencia de uso."));
        foreach(var proof in n.Evidence.Take(6))
            notes.Add(e.Usage(proof.Signal)+" · "+proof.Detail+(proof.Scene!=""?" · "+proof.Scene:""));
        if(!Relations || focus!=n)links.Add(Link(RouteLabel,"Intelligence",()=>Follow(n),true));
        else links.Add(Link(L.Assets,"Assets",()=>{group=Groups[n.IsAsset?0:1];Tab=0;return Task.CompletedTask;}));
        if(OptimizationExecutor.MayQuarantine(n))
            links.Add(Link(T("Review quarantine","Revisar cuarentena"),"Backups",()=>Review([n.Path])));
        links.AddRange(FileLinks(n.Path,n.IsAsset));
        if(n.Guid!="")links.Add(Link(T("Copy GUID","Copiar GUID"),"Copy",async()=>{await Ui.Copy(n.Guid);Shell.Notify(L.Copied);}));
        Inspect(n.File.Name,n.Path,FileIcon(n.Path),n.External?e.Usage(UsageSignal.External):L.CategoryName(n.File.Kind),fields,notes,links);
    }
}
