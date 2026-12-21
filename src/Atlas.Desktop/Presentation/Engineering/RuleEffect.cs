using System.Collections.ObjectModel;
using Atlas.Engineering;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class RuleEffect:ObservableObject
{
    readonly RuleDraft draft;
    readonly ObservableCollection<RuleEffect> siblings;
    public Choice<AutoAction>[] Actions {get;}
    public Choice<string>[] Choices {get;private set;}=[];
    [ObservableProperty] Choice<string>? option;
    [ObservableProperty] string text="";
    public bool Pick=>Choices.Length>0;
    public bool Entry=>Kind.Value is AutoAction.Notify or AutoAction.Log or AutoAction.OptimizeRequest or AutoAction.Review or AutoAction.Tag;
    public bool Fixed=>!Pick && !Entry;
    public string Access=>string.Join(" · ",new RuleStep(Kind.Value).Permissions.Select(p=>draft.E.Name(p)));
    public string Parameter=>Kind.Value==AutoAction.Tag?draft.E.T("Project tag","Etiqueta de proyecto"):
        draft.E.T("Note (optional)","Nota opcional");
    public string Label=>draft.E.T("Action","Acción");
    public string UpLabel=>draft.E.T("Move up","Subir");
    public string DownLabel=>draft.E.T("Move down","Bajar");
    public string RemoveLabel=>draft.E.T("Remove action","Quitar acción");
    public bool Multiple=>siblings.Count>1;
    public bool CanUp=>siblings.IndexOf(this)>0;
    public bool CanDown=>siblings.IndexOf(this)<siblings.Count-1;
    Choice<AutoAction> kind;
    public Choice<AutoAction> Kind
    {
        get=>kind;
        set
        {
            if(value==null || kind==value)return;
            kind=value;
            Populate("");
            OnPropertyChanged("");
        }
    }
    internal RuleEffect(RuleDraft owner,ObservableCollection<RuleEffect> group,RuleStep step)
    {
        draft=owner;siblings=group;
        Actions=owner.Pick<AutoAction>();kind=Actions.Single(a=>a.Value==step.Action);
        Populate(step.Parameter);
        PropertyChanged+=(_,_)=>draft.RefreshSummary();
    }

    void Populate(string parameter)
    {
        Choices=kind.Value switch
        {
            AutoAction.ConvertCopy=>Presets.BuiltIn.Select(p=>new Choice<string>(p.Name,p.Name)).ToArray(),
            AutoAction.Report=>Enum.GetValues<AutoReport>().Select(v=>new Choice<string>(v.ToString(),draft.E.Name(v))).ToArray(),
            _=>[]
        };
        Option=Choices.FirstOrDefault(p=>p.Value==parameter)??Choices.FirstOrDefault();
        Text=Entry?parameter:"";
    }
    internal void RefreshOrder(){OnPropertyChanged(nameof(Multiple));OnPropertyChanged(nameof(CanUp));OnPropertyChanged(nameof(CanDown));}
    internal RuleStep Read()=>new(kind.Value,Option?.Value??Text.Trim());
    [RelayCommand] void Remove()=>siblings.Remove(this);
    [RelayCommand] void Up(){if(CanUp){int i=siblings.IndexOf(this);siblings.Move(i,i-1);}}
    [RelayCommand] void Down(){if(CanDown){int i=siblings.IndexOf(this);siblings.Move(i,i+1);}}
}
