using Atlas.Engineering;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

/// <summary>The editor projects the typed tree into keyboard order. Indentation is visual only.</summary>
public sealed partial class RuleClause:ObservableObject
{
    readonly RuleDraft draft;
    readonly RuleClause? parent;
    readonly List<RuleClause> children=[];
    readonly int depth;
    public bool Group {get;}
    public bool Child=>parent!=null;
    public Thickness Indent=>new(12*depth,0,0,0);
    public bool CanGrow=>depth<5 && draft.Clauses.Length<48;
    public bool CanGroup=>depth<4 && draft.Clauses.Length<47;
    public Choice<RuleFact>[] Fields {get;}
    public Choice<TestOp>[] Operators {get;private set;}=[];
    public Choice<string>[] Choices {get;private set;}=[];
    public bool Pick=>Choices.Length>0;
    [ObservableProperty] bool not;
    [ObservableProperty] string text="";
    Choice<TestOp> currentOperator=null!;
    public Choice<TestOp> Operator {get=>currentOperator;set=>SetProperty(ref currentOperator,value);}
    [ObservableProperty] Choice<string>? selected;
    Choice<RuleFact> currentField;
    public Choice<RuleFact> Field
    {
        get=>currentField;
        set
        {
            if(value==null || value==currentField)return;
            currentField=value;
            Fill(new(value.Value));
            OnPropertyChanged("");
        }
    }
    EngineeringLanguage E=>draft.E;
    public string AddLabel=>E.T("Condition","Condición");
    public string GroupLabel=>E.T("Group","Grupo");
    public string NegateLabel=>E.T("NOT","NO");
    public string RemoveLabel=>E.T("Remove condition or group","Quitar condición o grupo");
    public string OpLabel=>E.T("Operator","Operador");
    public string ExpectedLabel=>E.T("Value","Valor");
    public string Hint
    {
        get
        {
            var kinds=RuleFields.Compatible(Field.Value);
            return kinds.Length>0?string.Join(", ",kinds.Select(k=>E.Name(k))):Field.Label;
        }
    }

    internal RuleClause(RuleDraft owner,RuleClause? container,RuleTest condition)
    {
        draft=owner;parent=container;Group=condition.Group;
        depth=parent==null?0:parent.depth+1;
        Fields=draft.Pick(Enum.GetValues<RuleFact>().Where(f=>(f is RuleFact.All or RuleFact.Any)==Group));
        currentField=Fields.Single(c=>c.Value==condition.Field);
        Not=condition.Not;
        foreach(var child in condition.Children??[])children.Add(new(owner,this,child));
        Fill(condition);
        PropertyChanged+=(_,_)=>draft.RefreshSummary();
    }
    void Fill(RuleTest data)
    {
        Operators=draft.Pick(RuleFields.Operators(data.Field));
        Operator=Operators.FirstOrDefault(o=>o.Value==data.Operator)??Operators[0];
        Choices=RuleFields.Values(data.Field).Select(x=>new Choice<string>(x,E.FactValue(data.Field,x))).ToArray();
        Selected=Choices.FirstOrDefault(x=>x.Value==data.Value)??Choices.FirstOrDefault();
        Text=data.Value;
    }

    internal IEnumerable<RuleClause> Flatten()
    {
        yield return this;
        foreach(var branch in children)
            foreach(var row in branch.Flatten())yield return row;
    }
    internal RuleTest Read()
    {
        if(Group)return new(Field.Value,Not:Not,Children:children.Select(c=>c.Read()).ToArray());
        string argument=Selected?.Value??Text.Trim();
        if(RuleFields.Number(Field.Value))argument=argument.Replace(',','.');
        return new(Field.Value,Operator.Value,argument,Not);
    }

    static RuleTest Default=>new(RuleFact.Kind,Value:"Texture");
    [RelayCommand] public void Add()
    {
        if(!Group || !CanGrow)return;
        children.Add(new(draft,this,Default));draft.RefreshTree();
    }
    [RelayCommand] public void Nest()
    {
        if(!Group || !CanGroup)return;
        children.Add(new(draft,this,new(RuleFact.Any,Children:[Default])));draft.RefreshTree();
    }
    [RelayCommand] void Remove()
    {
        if(parent!=null && parent.children.Remove(this))draft.RefreshTree();
    }
}
