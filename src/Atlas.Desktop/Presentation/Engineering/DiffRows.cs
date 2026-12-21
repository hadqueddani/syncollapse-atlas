using Atlas.Core;
using Atlas.Engineering;

namespace Atlas.Desktop;

public sealed partial class DiffModel
{
    sealed record ImpactLine(string Title,string Source,string A,string B,string Delta,string Icon,string Hint="",EvidenceDelta? Metric=null);
    VersionDelta? focused;
    string CountTitle=>T("Changes","Cambios");
    string GrowthTitle=>T("Storage Δ","Espacio Δ");
    string ImpactTitle=>T("Impact","Impacto");
    string ChangeTitle=>T("Change","Variación");
    string MatchTitle=>T("Match","Relación");
    string OverviewHint=>T("GUID links cover readable serialized references. Dynamic loading and binary dependencies may be missing.",
        "Los enlaces GUID proceden de referencias serializadas legibles. Pueden faltar las cargas dinámicas y dependencias binarias.");
    string ReviewTitle=>T("Review scope","Revisar alcance");

    void SetTotals()
    {
        if(Pair is not {} p){Metrics=[];return;}
        Metrics=[new(CountTitle,p.Changes.Length.ToString("N0")),
            new(T("Added / removed","Altas / bajas"),$"+{p.Added:N0} / −{p.Removed:N0}"),
            new(GrowthTitle,E.Delta(p.Growth)),new(T("Affected","Afectados"),p.Affected.ToString("N0"),OverviewHint)];
    }

    IEnumerable<ImpactLine> ProjectImpact(ProjectComparison p)
    {
        var x=p.A.Stamp;var y=p.B.Stamp;
        yield return new(GrowthTitle,L.Files,E.Size(x.Bytes),E.Size(y.Bytes),E.Delta(p.Growth),"Storage");
        yield return new(L.Files,CountTitle,x.Count.ToString("N0"),y.Count.ToString("N0"),(y.Count-x.Count).ToString("+#,0;-#,0;0"),"File");
        string Change(bool different)=>different?T("Review","Revisar"):"—";
        yield return new("Unity","ProjectVersion.txt",x.Unity,y.Unity,Change(p.UnityChanged),"Projects");
        yield return new(T("Render pipeline","Pipeline de render"),"GraphicsSettings",x.Pipeline,y.Pipeline,Change(p.PipelineChanged),"Projects");
        yield return new(L.Dependencies,T("Lost / new","Perdidas / nuevas"),"−"+p.LostLinks,"+"+p.NewLinks,
            (p.NewLinks-p.LostLinks).ToString("+#,0;-#,0;0"),"Dependencies",OverviewHint);
        yield return new(T("Moves and renames","Movimientos y cambios de nombre"),MatchTitle,"—","—",p.Moved.ToString("N0"),"Folder");
        if(p.HasWarnings)yield return new(ReviewTitle,"GUID · LFS",x.Skipped+" / "+x.Partial,y.Skipped+" / "+y.Partial,
            "⚠","Warning",Coverage(p));
        foreach(var item in linked)
        {
            string note=string.Join(" · ",item.Warnings.Select(E.ImpactWarning));
            if(item.Regression)note=T("Possible regression","Posible regresión");
            var icon=item.Kind switch {EvidenceKind.Build=>"Builds",EvidenceKind.Performance=>"Performance",_=>"Memory"};
            yield return new(E.Revision(item.Measure),EvidenceName(item.Kind),E.ImpactValue(item,item.Before),
                E.ImpactValue(item,item.After),E.ImpactValue(item,item.Change,true),item.Regression?"Warning":icon,note,item);
        }
    }

    string Coverage(ProjectComparison p)
    {
        var x=p.A.Stamp;var y=p.B.Stamp;
        var messages=new List<string>();
        void Count(int n,string en,string es){if(n>0)messages.Add(T(en,es)+" "+n);}
        Count(p.Approximate,"Approximate matches","Coincidencias aproximadas");
        Count(p.DuplicateGuids,"Repeated GUIDs","GUID repetidos");
        Count(x.Pointers+y.Pointers,"Git LFS pointers","Punteros Git LFS");
        Count(x.Skipped+y.Skipped,"Skipped entries","Archivos omitidos");
        Count(x.Partial+y.Partial,"Partial files","Archivos parciales");
        if(p.DifferentScope)messages.Add(T("Cache coverage differs","Cobertura de caché distinta"));
        return string.Join("   ·   ",messages);
    }

    protected override async Task Refilter(CancellationToken ct)
    {
        string key=Find.Trim();
        if(Reading){await FileRows(ct);return;}
        Hint="";
        if(History)
        {
            var rows=snapshots.Where(x=>Matches(x.Stamp.Name,key) || Matches(x.Stamp.Commit,key) ||
                Matches(x.Id.ToString(),key)).ToArray();
            Table.Set(L,T("Snapshot","Instantánea"),L.Files,L.EngSize,T("Reused","Reutilizados"),rows,x=>
                new(x,"#"+x.Id+"   "+x.Stamp.Name,L.Date(x.Stamp.Utc),x.Stamp.Count.ToString("N0"),E.Size(x.Stamp.Bytes),
                    x.Reused.ToString("N0"),"History"),Array.FindIndex(rows,x=>x.Source==a),emptyLabel:MetaHint);
            Hint=SpaceLabel;
        }
        else if(Pair is not {} pair || Options || Linking)
        {
            Table.Reset();
            Inspect(Title,Linking?ApplyLabel:Options?L.Settings:"",ToolIcon,L.Inspector,[],
                Linking?[AttachHint,LinkReview]:Options?[OptionsHint,RetentionHint]:[MissingHint,OriginHint,MetaHint],
                [Link(L.Backups,"Backups",()=>Shell.NavigateAsync(Area.Backups)),Link(L.VersionControl,"VersionControl",()=>Shell.NavigateAsync(Area.VersionControl))]);
        }
        else if(Impact)
        {
            ImpactLine[] rows=[..ProjectImpact(pair).Where(x=>Matches(x.Title,key) || Matches(x.Source,key))];
            Table.Set(L,ImpactTitle,"A","B",ChangeTitle,rows,x=>new(x,x.Title,
                x.Metric?.Regression==true?x.Hint:x.Source,x.A,x.B,x.Delta,x.Icon));
            Hint=linked.Length>0?LinkReview:T("Use Evidence to compare builds, memory and frame times.","En Evidencias puedes comparar compilaciones, memoria y fotogramas.");
        }
        else
        {
            var flag=filter?.Value??0;int sort=order?.Value??0;
            var selection=focused;
            var result=await Task.Run(()=>
            {
                var matches=pair.Changes.Where(x=>
                {
                    ct.ThrowIfCancellationRequested();
                    return (flag==0 || (x.Flags&flag)!=0) && (Matches(x.Path,key) || Matches(x.From?.Path??"",key) ||
                        Matches(x.CurrentGuid,key) || Matches(x.PriorGuid,key));
                });
                var sorted=sort switch
                {
                    1=>matches.OrderBy(x=>x.Path,StringComparer.OrdinalIgnoreCase),
                    2=>matches.OrderByDescending(x=>x.To?.Bytes??0),
                    3=>matches.OrderByDescending(x=>x.NewLinks.Length),
                    _=>matches
                };
                var set=sorted.ToArray();
                return (Rows:set,Index:selection==null?0:Array.IndexOf(set,selection));
            },ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,L.Files,L.EngStatus,MatchTitle,GrowthTitle,result.Rows,x=>
                new(x,Name(x.Path),x.From!=null && x.From.Path!=x.Path?"← "+x.From.Path:Parent(x.Path),
                    PrimaryChange(x),E.Revision(x.Match),E.Delta(x.Growth),FileIcon(x.Path)),result.Index,
                emptyLabel:pair.Changes.Length==0?T("The inspected files match.","Los archivos inspeccionados coinciden."):null);
            Hint=pair.HasWarnings?Coverage(pair):
                T("Double-click for details","Doble clic para detalles")+"    ·    "+T("Hashes reused","Hashes reutilizados")+"  "+(pair.A.Reused+pair.B.Reused).ToString("N0");
        }
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(HasSnapshot));
    }

    string PrimaryChange(VersionDelta file)
    {
        foreach(var flag in new[]{FileDelta.Added,FileDelta.Removed,FileDelta.Guid,FileDelta.Moved,
            FileDelta.Renamed,FileDelta.Edited,FileDelta.Importer})
            if((file.Flags&flag)!=0)return E.Revision(flag);
        return E.Edits(file.Flags);
    }

    protected override Task Activate(EvidenceRow row)=>row.Data switch
    {
        VersionDelta d=>OpenAsync(d),
        ImpactLine {Metric:{} m}=>GoCapture((m.B??m.A)!),
        PropertyChange edit=>ShowLine(edit),
        _=>base.Activate(row)
    };

    protected override void Select(EvidenceRow? row)
    {
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(HasSnapshot));
        if(Reading){SelectFileRow(row);return;}
        switch(row?.Data)
        {
            case VersionDelta d:
                focused=d;FileInspector(d,true);
                break;
            case SnapshotInfo s:
                var version=s.Stamp;
                Inspect(version.Name,L.Date(version.Utc),"History",E.Revision(VersionOrigin.Snapshot),
                    [new("Unity",version.Unity),new(L.EngSize,E.Size(version.Bytes)),new(L.Files,version.Count.ToString("N0")),
                    new("Git",version.Commit==""?"—":version.Commit),new(L.Backups,version.Backup==""?"—":version.Backup),new(E.Revision(FileDelta.Pipeline),version.Pipeline),
                    new(T("New entries","Entradas nuevas"),s.AddedEntries.ToString()),new(L.MemInventory,version.Evidence?.Inventory?.ToString()??"—"),
                    new(L.PerformanceTitle,version.Evidence?.Performance?.ToString()??"—"),new(L.MemSessions,version.Evidence?.Memory?.ToString()??"—"),
                    new(L.BuildTool,version.Evidence?.Build?.ToString()??"—")],[MetaHint],
                    [Link(SaveAsA,"Diff",()=>{SetSource("A",s.Source);return Task.CompletedTask;},true),
                    Link(SaveAsB,"Diff",()=>{SetSource("B",s.Source);return Task.CompletedTask;}),Link(DeleteLabel,"History",DeleteSnapshotAsync)]);
                break;
            case ImpactLine impact:
                var metric=impact.Metric;
                var links=new List<PageButton>();
                void Open(string side,Capture? capture)
                {
                    if(capture!=null)links.Add(Link(side+"   ·   "+EvidenceName(capture.Header.Family)+"   #"+capture.Id,
                        impact.Icon,()=>GoCapture(capture)));
                }
                Open("A",metric?.A);Open("B",metric?.B);
                if(metric==null)links.Add(Link(ApplyLabel,"Diff",()=>{Tab=2;return Task.CompletedTask;}));
                Inspect(impact.Title,impact.Source,impact.Icon,ImpactTitle,
                    [new("A",impact.A),new("B",impact.B),new(ChangeTitle,impact.Delta,true),
                    ..metric?.A!=null?new[]{new DetailField("A · "+T("Capture time","Hora de captura"),E.Time(metric.A.Header.Utc))}:[],
                    ..metric?.B!=null?new[]{new DetailField("B · "+T("Capture time","Hora de captura"),E.Time(metric.B.Header.Utc))}:[]],
                    [impact.Hint,metric==null?OverviewHint:LinkReview],links);
                break;
            default:Inspect(Title,"",ToolIcon,L.Inspector,[],[History?MetaHint:OverviewHint]);break;
        }
    }

    void FileInspector(VersionDelta d,bool action)
    {
        var metadata=(d.To?.Meta??d.From?.Meta)==true;
        var fields=new List<DetailField>
        {
            new("A",d.From?.Path??"—"),new("B",d.To?.Path??"—"),new(GrowthTitle,E.Delta(d.Growth),true),
            new(MatchTitle,E.Revision(d.Match)+"  ·  "+E.Usage(d.Confidence)),
            new("A · "+L.EngSize,E.Size(d.From?.Bytes)),new("B · "+L.EngSize,E.Size(d.To?.Bytes)),
            new("A · GUID",d.PriorGuid==""?"—":d.PriorGuid),new("B · GUID",d.CurrentGuid==""?"—":d.CurrentGuid),
            new("A · SHA-256",d.From?.Hash??""),new("B · SHA-256",d.To?.Hash??""),
            new(L.Dependencies,$"+{d.NewLinks.Length:N0}   /   −{d.LostLinks.Length:N0}")
        };
        List<string> notes=[];
        if(d.Match==IdentityMatch.Name)notes.Add(T("Inferred from a unique name and similar size. Verify the identity.","Inferido por nombre único y tamaño similar. Comprueba la identidad."));
        if(Pair?.A.HasContent==false || Pair?.B.HasContent==false)notes.Add(E.Message("metadataOnly"));
        if(d.Flags.HasFlag(FileDelta.LfsPointer))notes.Add(T("LFS pointer only. Atlas does not fetch the object.","Solo puntero LFS. Atlas no descarga el objeto."));
        if(!action)AddMediaFields(fields,notes);
        List<PageButton> buttons=[];
        if(action)buttons.Add(Link(OpenLabel,"Diff",()=>OpenAsync(d),true));
        if(!metadata && d.Flags.HasFlag(FileDelta.Importer) && Pair?.Importer(d.Path) is {} related)
            buttons.Add(Link(T("Inspect .meta","Ver .meta"),"File",()=>OpenAsync(related)));
        bool workingB=b.Kind==VersionOrigin.Project && d.To!=null;
        bool workingA=a?.Kind==VersionOrigin.Project && d.From!=null;
        buttons.AddRange(FileLinks(workingB?d.To!.Path:workingA?d.From!.Path:d.Path,!metadata && (workingA || workingB)));
        Inspect(Name(d.Path),E.Edits(d.Flags),FileIcon(d.Path),Title,fields,notes,buttons);
    }
}
