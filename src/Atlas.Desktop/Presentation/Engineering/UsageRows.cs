using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class IntelligenceModel
{
    sealed record ShapeRow(UsageNode Node,SurveyedModel? Model);
    sealed record TraceRow(UsageNode Target,UsageProof Proof,int Depth=0);
    sealed record JournalItem(ActionSummary Summary,string[] Paths,long Bytes,string Issue);
    string TypeTitle=>T("Evidence","Evidencia");
    string LinkCount(UsageNode n)=>$"{n.Incoming.Count:N0} / {n.Outgoing.Count:N0}";
    static bool InGroup(UsageNode n,int key)=>key switch
    {
        0=>n.IsAsset,1=>true,2=>n.EntryPoint,3=>n.Shared,4=>n.Exclusive,5=>n.Cycle!=0,
        6=>n.Evidence.Any(e=>e.Signal==UsageSignal.Dynamic),7=>n.Ambiguous,8=>n.Gap,9=>OptimizationExecutor.MayQuarantine(n),
        >=200=>(int)n.File.Kind==key-200,_=>(int)n.State==key-100
    };
    protected override async Task Refilter(CancellationToken ct)
    {
        var key=Find.Trim();
        var e=E;
        if(History)
        {
            long project=ProjectId;
            var data=await Task.Run(()=>
            {
                List<JournalItem> list=[];
                foreach(var record in Hub.Store.HistoryOfActions(project,2000))
                {
                    ct.ThrowIfCancellationRequested();
                    var job=Hub.Store.Action(project,record.Id);
                    if(job.Plan.AssetReview is {} review && (Matches(record.Id,key) || review.Paths.Any(path=>Matches(path,key))))
                        list.Add(new(record,review.Paths,job.BackedUp,job.Issue));
                }
                return list;
            },ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,L.EngHistory,L.Files,L.EngSize,L.EngStatus,data,x=>new(x,Name(x.Paths[0]),e.Time(x.Summary.Utc),
                x.Paths.Length.ToString("N0"),e.Size(x.Bytes),e.Name(x.Summary.State),"History"),
                emptyLabel:T("Verified quarantine records will appear here.","Aquí aparecerán los registros de cuarentena."));
            Hint=T("Recovery keeps each asset and its original .meta together.","La recuperación conserva cada recurso y su .meta original.");
        }
        else if(Rules || Graph is not {} graph)
        {
            Table.Reset();
            Hint="";
            Inspect(Title,"",ToolIcon,L.Inspector,[],[Rules?RuleHint:IntroHint,E.EvidenceLimit]);
        }
        else if(Browse)
        {
            int g=group?.Value??0,s=sort?.Value??0;
            var rows=await Task.Run(()=>
            {
                var found=graph.Nodes.Where(n=>
                {
                    ct.ThrowIfCancellationRequested();
                    return InGroup(n,g) && (Matches(n.Path,key) || Matches(n.Guid,key) || Matches(n.Assembly,key));
                });
                return (s switch
                {
                    1=>found.OrderBy(n=>n.Path,StringComparer.OrdinalIgnoreCase),
                    2=>found.OrderByDescending(n=>n.Incoming.Count),
                    _=>found.OrderByDescending(n=>n.File.Bytes)
                }).ToArray();
            },ct);
            ct.ThrowIfCancellationRequested();
            var initial=focus==null?0:Array.IndexOf(rows,focus);
            Table.Set(L,L.Assets,L.EngSize,T("In / out","Entra / sale"),L.EngStatus,rows,n=>
                new(n,n.File.Name,n.File.Folder,n.External?"—":e.Size(n.File.Bytes),LinkCount(n),e.Usage(n.State),
                    FileIcon(n.Path),selected:picked.Contains(n.Path),mark:OptimizationExecutor.MayQuarantine(n)?Pick:null),Math.Max(initial,0));
            Hint=graph.ReadGaps>0?T("Partial coverage. Review read gaps before quarantine.","Cobertura parcial. Revisa los errores de lectura antes de la cuarentena."):e.EvidenceLimit;
        }
        else if(Relations && focus is {} current)
        {
            int direction=relation?.Value??0;
            var rows=await Task.Run(()=>
            {
                IEnumerable<TraceRow> found=direction switch
                {
                    1=>current.Outgoing.Select(x=>new TraceRow(x.Target,x.Evidence,1)),
                    2=>current.Incoming.Select(x=>new TraceRow(x.Source,x.Evidence,1)),
                    3 or 4=>graph.Traverse(current,direction==4,ct).Select(x=>new TraceRow(x.Node,x.Edge.Evidence,x.Depth)),
                    5=>graph.Chain(current).Select((x,i)=>new TraceRow(x,new(x.Reason,x.Path),i)),
                    6=>graph.Nodes.Where(x=>current.Cycle!=0 && x.Cycle==current.Cycle)
                        .Select(x=>new TraceRow(x,new(UsageSignal.Cycle,"#"+current.Cycle))),
                    _=>current.Evidence.Prepend(new(current.Reason,current.Path))
                        .Select(p=>new TraceRow(current,p))
                };
                return found.Where(x=>
                {
                    ct.ThrowIfCancellationRequested();
                    return Matches(x.Target.Path,key) || Matches(x.Proof.Detail,key) || Matches(x.Proof.Constraint,key);
                }).ToArray();
            },ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,TypeTitle,T("Depth","Nivel"),"fileID",T("Confidence","Confianza"),rows,r=>
                new(r,direction==0?e.Usage(r.Proof.Signal):r.Target.File.Name,direction==0?r.Proof.Detail:r.Target.Path,
                    direction==0?"—":r.Depth.ToString(),r.Proof.FileId?.ToString()??"—",e.Usage(r.Proof.Confidence),FileIcon(r.Target.Path)));
            Hint=current.Path+"  ·  "+e.Usage(current.State)+"  ·  "+LinkCount(current);
        }
        else if(Scenes && Related is {} related)ShowVisit(related,key);
        else if(Scenes)
        {
            var a=left?.Value;var b=right?.Value;
            if(a!=null && b!=null && a!=b)
            {
                var rows=await Task.Run(()=>graph.Compare(a,b,ct).Where(r=>Matches(r.Asset.Path,key)).ToArray(),ct);
                ct.ThrowIfCancellationRequested();
                Table.Set(L,L.Assets,"A","B",L.EngSize,rows,r=>new(r,r.Asset.File.Name,r.Asset.Path,
                    r.Left?"A":"—",r.Right?"B":"—",e.Size(r.Asset.File.Bytes),FileIcon(r.Asset.Path)));
                Hint=T("A and B indicate observation in the selected sessions. A dash means no observation.","A y B indican presencia observada. El guion indica que no hay observaciones.");
            }
            else
            {
                var rows=await Task.Run(()=>graph.Observations.Where(o=>(a==null || o.Scene==a.Scene && o.Capture.Id==a.Session) &&
                    (Matches(o.Asset.Path,key) || Matches(o.Detail,key) || Matches(o.Scene,key))).ToArray(),ct);
                ct.ThrowIfCancellationRequested();
                Table.Set(L,L.Assets,T("Scene","Escena"),T("Sample","Muestra"),T("Session","Sesión"),rows,
                    r=>new(r,r.Asset.File.Name,r.Detail,r.Scene,r.Index.ToString("N0"),"#"+r.Capture.Id+(r.Historical?" *":""),FileIcon(r.Asset.Path)),
                    emptyLabel:T("Import a Unity session with asset events or an inventory.","Importa una sesión de Unity con eventos de recursos o un inventario."));
                Hint=T("Select two scenes to compare. * Historical or synthetic observations.","Elige dos escenas para comparar. * Observaciones históricas o sintéticas.");
            }
        }
        else if(Models)
        {
            var survey=ModelCosts;
            var order=byModel?.Value??0;
            var rows=await Task.Run(()=>
            {
                var sources=survey==null
                    ? graph.Nodes.Where(x=>x.IsAsset && x.File.Kind==AssetKind.Model && Atlas.Optimizer.Geometry.GeometryEngine.CanRead(x.Path))
                        .Select(x=>new ShapeRow(x,null))
                    : survey.Rows.Select(m=>new ShapeRow(graph.Find(m.Path)!,m));
                return sources.Where(x=>
                {
                    ct.ThrowIfCancellationRequested();
                    return Matches(x.Node.Path,key) || Matches(x.Node.Guid,key);
                }).OrderByDescending(x=>order switch
                {
                    1=>(long?)x.Model?.Shape?.Vertices,2=>x.Model?.Shape?.BufferBytes,3=>x.Node.File.Bytes,_=>x.Model?.Shape?.Triangles
                }).ThenByDescending(x=>x.Node.File.Bytes).ThenBy(x=>x.Node.Path,StringComparer.Ordinal).ToArray();
            },ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,T("Source model","Modelo original"),L.MTriangles,L.MVertices,T("Buffers","Búferes"),rows,x=>
                new(x,x.Node.File.Name,x.Model?.Error is {} error?L.MediaError(error):x.Node.File.Folder,
                    x.Model?.Shape?.Triangles.ToString("N0")??"—",x.Model?.Shape?.Vertices.ToString("N0")??"—",
                    x.Model?.Shape is {} m?e.Size(m.BufferBytes):"—","Models"),
                emptyLabel:key.Length>0?null:T("No supported models in Assets.","No hay modelos compatibles en Assets."));
            Hint=survey==null?ModelHint:survey.Measured+" / "+survey.Available+"  ·  "+T("Verified cache","Caché verificada")+"  "+survey.Reused+"  ·  "+T("Uncompressed source buffers","Búferes de origen sin comprimir");
        }
        else if(Similar)
        {
            var matches=MatchesFound;
            var rows=await Task.Run(()=>((matches?.Pairs??[]).Where(x=>Matches(x.A,key)||Matches(x.B,key)).Cast<object>()
                .Concat((matches?.Skipped??[]).Where(x=>Matches(x.Path,key)))).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,T("Pair","Par"),"A","B",T("Match","Similitud"),rows,r=>r is SimilarityHit pair?
                new(r,Name(pair.A)+"  ↔  "+Name(pair.B),e.Usage(pair.Kind),pair.DetailA,pair.DetailB,
                    pair.Exact?"SHA-256":e.Percent(pair.Score*100),FileIcon(pair.A)):
                new(r,Name(((SkippedMatch)r).Path),((SkippedMatch)r).Path,"","",T("Skipped","Omitido"),"Info"),
                emptyLabel:matches==null?T("Choose Find matches to compare asset content.","Usa Buscar pares para comparar los recursos."):null);
            Hint=matches?.Limited==true?T("Candidate sampling was limited. Results may be incomplete.","Muestreo de candidatos limitado. Puede faltar algún resultado."):e.SimilarityLimit;
        }
        else Table.Reset();
        Changed();
    }

    void Pick(EvidenceRow row,bool value)
    {
        if(row.Data is not UsageNode n)return;
        if(!value)picked.Remove(n.Path);
        else if(picked.Count>=100)
        {
            row.ShowPick(false);
            Shell.Notify(T("Review up to 100 assets at once.","Revisa hasta 100 recursos por vez."));return;
        }
        else picked.Add(n.Path);
        OnPropertyChanged(nameof(QuarantineLabel));OnPropertyChanged(nameof(HasPicked));
    }
    [RelayCommand] void ClearPicked()
    {
        picked.Clear();foreach(var row in Table.Rows)row.ShowPick(false);Changed();
    }
    [RelayCommand] Task PreviousAsync()=>previous.TryPop(out var node)?Follow(node,true):Task.CompletedTask;
    Task Follow(UsageNode node,bool back=false)
    {
        if(!back && focus!=null && focus!=node)previous.Push(focus);
        focus=node;tab=1;FindValue="";
        if(!back)relation=Directions[node.Outgoing.Count>0?1:node.Incoming.Count>0?2:0];
        Changed();
        return RefreshRows();
    }
}
