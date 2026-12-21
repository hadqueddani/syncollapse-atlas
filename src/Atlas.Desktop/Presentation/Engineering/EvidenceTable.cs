using System.Windows.Input;
using Atlas.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record DetailField(string Title,string Value,bool Emphasis=false);
public sealed record Metric(string Title,string Value,string Hint="");
public sealed record PageButton(string Title,string Icon,ICommand Command,bool Primary=false);
public sealed record PlotPoint(string Label,long? Bytes,object Data,string Detail);
public sealed record MeterRow(string Title,string Value,double Fraction,object Data,string Icon="File",string Hint="")
{
    public string Tip=>Hint.Length>0?Hint:Title+"   "+Value;
}

public sealed class EvidenceRow : ObservableObject
{
    public object Data {get;}
    public string Name {get;}
    public string Subtitle {get;}
    public string First {get;}
    public string Second {get;}
    public string Third {get;}
    public string Icon {get;}
    public double Fraction {get;}
    public bool Bar=>Fraction>0;
    public bool Secondary=>Subtitle.Length>0;
    public bool ReserveCheck {get;internal set;}
    public bool Pickable=>mark!=null;
    public bool HasIcon=>Icon!="";
    public bool Group {get;}
    public string Description=>string.Join("   ·   ",new[]{Name,Subtitle,First,Second,Third}.Where(s=>s.Length>0));
    readonly Action<EvidenceRow,bool>? mark;
    bool picked;
    public bool Picked
    {
        get=>picked;
        set { if(SetProperty(ref picked,value))mark?.Invoke(this,value); }
    }
    public void ShowPick(bool state)=>SetProperty(ref picked,state,nameof(Picked));

    public EvidenceRow(object data,string name,string subtitle,string first,string second,string third,string icon="File",
        double fraction=0,bool selected=false,Action<EvidenceRow,bool>? mark=null,bool group=false)
    {
        Data=data; Name=name; Subtitle=subtitle; First=first; Second=second; Third=third; Icon=icon;
        Fraction=Math.Clamp(fraction,0,100);picked=selected;this.mark=mark;Group=group;
    }
}

/// <summary>Virtualized list with a bounded page of view models. Filter and sort data off the UI thread.</summary>
public sealed partial class EvidenceTable : ObservableObject
{
    const int PageSize=180;
    Func<int,EvidenceRow>? factory;
    int start;
    public Words L {get; private set;}=new(false);
    public string Title {get; private set;}="";
    public string First {get; private set;}="";
    public string Second {get; private set;}="";
    public string Third {get; private set;}="";
    public string EmptyLabel {get; private set;}="";
    public int Total {get;private set;}
    int? countOverride;
    public string Count=>countOverride.HasValue && !Many?countOverride.Value.ToString("N0"):Total>PageSize?$"{start+1:N0}–{start+Rows.Length:N0}  /  {Total:N0}":Total.ToString("N0");
    public bool Empty=>Total==0;
    public bool Many=>Total>PageSize;
    public bool Prev=>start>0;
    public bool Next=>start+PageSize<Total;
    public EvidenceRow[] Rows {get;private set;}=[];
    EvidenceRow? selection;
    bool filling;
    public EvidenceRow? Selection
    {
        get=>selection;
        set
        {
            if(filling || value==null || !Rows.Contains(value))return;
            if(SetProperty(ref selection,value))Inspect?.Invoke(value);
        }
    }
    internal Action<EvidenceRow?>? Inspect {get;set;}
    internal Func<EvidenceRow,Task>? Open {get;set;}

    public void Set<T>(Words words,string title,string first,string second,string third,IReadOnlyList<T> data,
        Func<T,EvidenceRow> display,int initial=0,string? emptyLabel=null,int? count=null)
    {
        countOverride=count;
        L=words;Title=title;First=first;Second=second;Third=third;Total=data.Count;
        EmptyLabel=emptyLabel??words.T("No results for this selection.","No hay resultados para esta selección.");
        Rows=[];
        factory=i=>display(data[i]);
        Focus(initial);
    }
    public void Reset()
    {
        countOverride=null;
        Total=0;factory=null;Rows=[];selection=null;start=0;
        OnPropertyChanged("");
    }
    public void Focus(int index)
    {
        if(index>=start && index<start+Rows.Length)
        {
            Selection=Rows[index-start];
            return;
        }
        filling=true;
        try
        {
            index=Math.Clamp(index,0,Math.Max(0,Total-1));
            start=index/PageSize*PageSize;
            Rows=Enumerable.Range(start,Math.Min(PageSize,Total-start)).Select(i=>factory!(i)).ToArray();
            if(Rows.Any(r=>r.Pickable))foreach(var row in Rows)row.ReserveCheck=true;
            selection=Total==0?null:Rows[index-start];
            OnPropertyChanged(nameof(Rows));
            OnPropertyChanged("");
            OnPropertyChanged(nameof(Selection));
        }
        finally {filling=false;}
        Inspect?.Invoke(selection);
    }
    [RelayCommand] void Back(){if(Prev)Focus(start-PageSize);}
    [RelayCommand] void Forward(){if(Next)Focus(start+PageSize);}
    [RelayCommand] public Task ActivateAsync()=>selection==null?Task.CompletedTask:Open?.Invoke(selection)??Task.CompletedTask;
}
