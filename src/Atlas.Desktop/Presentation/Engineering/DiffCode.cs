using Atlas.Engineering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class DiffModel
{
    public CodeLine[] Lines {get;private set;}=[];
    int[] hunks=[];
    int maxColumn;
    bool unified,ignoreSpaces;
    [ObservableProperty] double column;
    [ObservableProperty] int lineIndex=-1;
    [ObservableProperty] string search="";
    public int MaxColumn=>maxColumn;
    public bool ScrollCode=>maxColumn>0;
    public bool Unified=>unified;
    public bool IgnoreSpaces=>ignoreSpaces;
    public string LayoutLabel=>Unified?T("Split view","En paralelo"):T("Unified","Unificar");
    public string SpaceAction=>IgnoreSpaces?T("Include spaces","Incluir espacios"):T("Ignore spaces","Omitir espacios");
    public string SearchHint=>T("Find in file","Buscar en archivo");
    public string PreviousLabel=>T("Previous change","Cambio anterior")+"    Shift+F7";
    public string NextLabel=>T("Next change","Cambio siguiente")+"    F7";
    public string NextMatch=>T("Next match","Siguiente coincidencia")+"    F3";
    public string ScrollLabel=>T("Horizontal position","Posición horizontal");
    public bool HasHunks=>hunks.Length>0;
    public string TextHint=>review?.Code is {} code?
        (Unified?T("Unified","Unificada"):"A   |   B")+"    ·    "+hunks.Length+" "+T("blocks","bloques")+
        $"    ·    {code.EndingsA} → {code.EndingsB}"+
        (IgnoreSpaces?T("    ·    Ignoring whitespace","    ·    Sin espacios"):"")+
        (code.Coarse?T("    ·    Large block shown in full","    ·    Bloque grande completo"):"")+
        (review.Structure.Partial?T("    ·    Partial structure","    ·    Estructura parcial"):""):"";

    async Task SetLines(CancellationToken ct)
    {
        if(review?.Code is not {} code)return;
        var split=Unified;
        int? before=LineIndex>=0 && LineIndex<Lines.Length?Lines[LineIndex].Left?.Number:null;
        int? after=LineIndex>=0 && LineIndex<Lines.Length?Lines[LineIndex].Right?.Number:null;
        var data=await Task.Run(()=>
        {
            var result=split?code.View(true).ToArray():code.Lines;
            List<int> blocks=[];int widest=0,at=-1;
            for(int i=0;i<result.Length;i++)
            {
                ct.ThrowIfCancellationRequested();
                var row=result[i];
                if(row.Kind!=LineChange.Same && (i==0 || result[i-1].Kind==LineChange.Same))blocks.Add(i);
                widest=Math.Max(widest,Math.Max(row.Left?.Text.Length??0,row.Right?.Text.Length??0));
                if(after!=null?row.Right?.Number==after:before!=null && row.Left?.Number==before)at=i;
            }
            return (result,blocks,widest,at);
        },ct);
        ct.ThrowIfCancellationRequested();
        Lines=data.result;hunks=[..data.blocks];maxColumn=Math.Max(0,data.widest-8);
        LineIndex=data.at>=0?data.at:hunks.FirstOrDefault();
        Column=0;
    }
    [RelayCommand] Task ChangeLayoutAsync()=>Run(LayoutLabel,async ct=>
    {
        if(!TextView)return;
        unified=!unified;
        await SetLines(ct);Changed();
        await Save(preferences with {Unified=unified},ct);
    });
    [RelayCommand] Task SpacesAsync()=>Run(SpaceAction,async ct=>
    {
        if(!TextView || Pair==null || detail==null)return;
        review=await details.CodeAsync(Pair,detail,!ignoreSpaces,ct);
        ignoreSpaces=!ignoreSpaces;
        await SetLines(ct);Changed();
        await Save(preferences with {IgnoreSpaces=ignoreSpaces},ct);
    });
    [RelayCommand] void Hunk(string direction)
    {
        if(hunks.Length==0)return;
        LineIndex=direction=="back"?hunks.LastOrDefault(i=>i<LineIndex,hunks[^1]):hunks.FirstOrDefault(i=>i>LineIndex,hunks[0]);
        Column=0;
    }
    [RelayCommand] public Task LocateAsync()=>Safe(async()=>
    {
        string value=Search;
        var data=Lines;int start=LineIndex;
        if(value.Length==0 || data.Length==0)return;
        int target=await Task.Run(()=>
        {
            for(int i=1;i<=data.Length;i++)
            {
                int index=(i+start)%data.Length;
                if(data[index].Matches(value))return index;
            }
            return -1;
        });
        if(Lines!=data || value!=Search)return;
        if(target<0){Shell.Notify(T("No matches","Sin coincidencias"));return;}
        LineIndex=target;
        int Offset(CodeSide? row)=>row?.Text.IndexOf(value,StringComparison.OrdinalIgnoreCase)??-1;
        int n=Offset(data[target].Right);
        Column=Math.Max(0,(n<0?Offset(data[target].Left):n)-5);
    });
}
