using Atlas.Engineering;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class DiffModel
{
    VersionDelta? detail;
    string[] owners=[];
    TextDetail? review;
    string unavailable="";
    string returnSearch="";
    int section;
    public bool Reading=>detail!=null;
    public string DetailPath=>detail?.Path??"";
    public string Extension=>Path.GetExtension(DetailPath).ToLowerInvariant();
    public string[] Sections {get;private set;}=[];
    public int Section
    {
        get=>section;
        set
        {
            if(!Ready || !Reading || section==value || value<0 || value>=Sections.Length)return;
            section=value;FindValue="";Table.Reset();Changed();Shell.InvalidateInspector();Schedule();
        }
    }
    public bool FileView=>Reading && section==0;
    public bool Properties=>Reading && section==1 && Sections.Length==3;
    public bool Related=>Reading && section==Sections.Length-1;
    public bool FileTable=>Properties || Related;
    public bool TextView=>FileView && review?.Code!=null;
    public bool NoPreview=>FileView && unavailable!="";
    public string Reason=>unavailable;
    public string BinaryText=>T("Binary change","Cambio binario");
    public string RelatedLabel=>T("Potential impact","Impacto potencial");
    public string PropertyLabel=>T("Unity & settings","Unity y ajustes");
    public string ContentLabel=>T("Contents","Contenido");
    public string FileHint=>Properties?(review?.Structure.Partial==true?
        T("Partial interpretation. Open the text to review all lines.","Interpretación parcial. Revisa todas las líneas en el texto."):
        T("Open a field to jump to its line in the text.","Abre un campo para saltar a su línea en el texto.")):OverviewHint;

    void ResetReading()
    {
        ModelPair?.Viewer.Clear();
        ModelPair=null;Standalone=false;
        if (Shell.Page==this)Shell.InvalidateInspector();
        ClearMedia();detail=null;review=null;unavailable="";section=0;owners=[];
        Lines=[];hunks=[];LineIndex=-1;Search="";Column=0;maxColumn=0;
        Sections=[];
    }

    [RelayCommand] public Task OpenFileAsync()=>Table.Selection?.Data is VersionDelta d?OpenAsync(d):Task.CompletedTask;
    [RelayCommand] public Task CloseFileAsync()=>Safe(async()=>
    {
        if(!Reading)return;
        ResetReading();FindValue=returnSearch;Table.Reset();Changed();await RefreshRows();
    });

    public Task OpenAsync(VersionDelta selected)=>Run(OpenLabel,async ct=>
    {
        if(Pair is not {} pair)return;
        if(!Reading)returnSearch=FindValue;
        var references=await Task.Run(()=>pair.Impact(selected,ct),ct);
        string issue="";
        GeometryPair? models=null;
        TextDetail? result=null;
        ComparedMedia? preview=null;
        ComparedFrames? images=null;
        try
        {
            if(selected.From!=null && !pair.A.HasContent || selected.To!=null && !pair.B.HasContent)
                issue=E.Message("metadataOnly");
            else if(GeometryChanges.Supported(selected))
            {
                try { models=await new GeometryChanges(geometry).CompareAsync(pair,selected,ct); }
                catch (MediaException ex)
                {
                    result=await details.CodeAsync(pair,selected,IgnoreSpaces,ct);
                    if(result.Code==null)issue=L.Error(ex);
                    else Shell.Notify(L.Error(ex));
                }
            }
            else if(DiffDetails.CanCompareMedia(selected))
            {
                var config=Shell.Options.ConverterExecutable;
                var caps=await Task.Run(()=>discovery.SelectAsync(config,ct),ct);
                preview=await details.MediaAsync(pair,selected,caps,ct);
                if(preview.A.Family!=Family.Audio)images=await preview.SeekAsync(0,ct);
            }
            else
            {
                result=await details.CodeAsync(pair,selected,IgnoreSpaces,ct);
                if(result.Limited)issue=E.Message("largeText");
                if(result.Binary)issue=selected.Flags.HasFlag(FileDelta.LfsPointer)?
                    "Git LFS   ·   "+(result.LfsA??"")+"\n"+(result.LfsB??""):BinaryText+"  ·  "+
                    T("No supported text or object structure detected.","No se detectó texto ni una estructura compatible.");
            }
            ct.ThrowIfCancellationRequested();
            if(Pair!=pair)return;
            ResetReading();
            detail=selected;owners=references;review=result;unavailable=issue;
            if(models!=null)ModelPair=new(Shell,geometry,models);
            media=preview;preview=null;
            if(media!=null)
            {
                if(images!=null)Present(images);
                MediaChoices();
            }
        }
        finally{preview?.Dispose();}
        Sections=review?.Structure.Available==true?
            [ContentLabel,PropertyLabel+"  ("+review.Structure.Properties.Length+")",RelatedLabel+"  ("+owners.Length+")"]:
            [ContentLabel,RelatedLabel+"  ("+owners.Length+")"];
        Table.Reset();FindValue="";
        await SetLines(ct);
        FileInspector(selected,false);Changed();Shell.InvalidateInspector();
    });
    async Task FileRows(CancellationToken ct)
    {
        if(detail==null)return;
        if(FileView){FileInspector(detail,false);return;}
        string query=Find.Trim();
        if(Properties && review!=null)
        {
            var properties=review.Structure.Properties;
            var list=await Task.Run(()=>properties.Where(x=>
            {
                ct.ThrowIfCancellationRequested();
                return Matches(x.Field,query) || Matches(x.Owner,query) || Matches(x.Name,query) ||
                    Matches(x.Before??"",query) || Matches(x.After??"",query) || Matches(x.ObjectId.ToString(),query);
            }).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,PropertyLabel,"A","B",ChangeTitle,list,x=>new(x,x.Field.Length==0?x.Type:x.Field,
                string.Join("   ·   ",new[]{x.Owner,x.Name,E.Revision(x.Kind)}.Where(t=>t!="").Distinct()),
                x.Before??"—",x.After??"—",E.Revision(x.Edit),"File"),emptyLabel:T(
                "No matching changes in supported fields.","No se encontraron cambios en los campos compatibles."));
        }
        else
        {
            var item=detail;var relatives=owners;
            var impact=await Task.Run(()=>item.NewLinks.Select(v=>new LinkRow(v,1)).Concat(item.LostLinks.Select(v=>new LinkRow(v,-1)))
                .Concat(relatives.Select(v=>new LinkRow(v,0))).Where(x=>
                {
                    ct.ThrowIfCancellationRequested();return Matches(x.Value,query);
                }).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            Table.Set(L,RelatedLabel,"A","B",L.EngStatus,impact,x=>new(x,x.Type==0?Name(x.Value):x.Value,
                x.Type==0?Parent(x.Value):"GUID",x.Type==0?E.Size(Pair?.A.Find(x.Value)?.Bytes):x.Type<0?"✓":"—",
                x.Type==0?E.Size(Pair?.B.Find(x.Value)?.Bytes):x.Type>0?"✓":"—",x.Type==0?
                T("Dependant","Dependiente"):E.Revision(x.Type<0?FileDelta.Removed:FileDelta.Added),"Dependencies"),
                emptyLabel:T("No static impact identified.","No se identificó impacto estático."));
        }
    }

    sealed record LinkRow(string Value,int Type);
    void SelectFileRow(EvidenceRow? row)
    {
        if(row?.Data is PropertyChange p)
            Inspect(p.Field==""?p.Type:p.Field,p.Name,"File",E.Revision(p.Kind),
                [new("A",p.Before??"—"),new("B",p.After??"—"),new(ChangeTitle,E.Revision(p.Edit)),
                new("fileID",p.ObjectId.ToString()),new("Class ID",p.ClassId.ToString()),new(T("Owner","Propietario"),p.Owner),
                new(T("Lines","Líneas"),$"{p.LineA}   →   {p.LineB}")],[FileHint],
                [Link(T("Show line","Ver línea"),"File",()=>ShowLine(p),true)]);
        else if(row?.Data is LinkRow r)
            Inspect(Name(r.Value),r.Value,"Dependencies",RelatedLabel,[],[OverviewHint],
                r.Type==0?FileLinks(r.Value,b.Kind==VersionOrigin.Project || a?.Kind==VersionOrigin.Project):[]);
        else if(detail!=null)FileInspector(detail,false);
    }
    Task ShowLine(PropertyChange edit)
    {
        Section=0;
        int found=Array.FindIndex(Lines,x=>x.Right?.Number==edit.LineB && edit.LineB>0 ||
            x.Left?.Number==edit.LineA && edit.LineA>0 && edit.LineB<=0);
        if(found>=0){LineIndex=found;Column=0;}
        return Task.CompletedTask;
    }
}
