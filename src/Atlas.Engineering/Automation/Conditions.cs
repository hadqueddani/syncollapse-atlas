using System.Globalization;
using System.Text.Json.Serialization;
using Atlas.Core;

namespace Atlas.Engineering;

public static class RuleFields
{
    public static bool Known<T>(string value) where T:struct,Enum=>Enum.GetNames<T>().Contains(value,StringComparer.Ordinal);
    public static bool Number(RuleFact field)=>field is RuleFact.SizeMiB or RuleFact.Resolution or RuleFact.Width or RuleFact.Height or
        RuleFact.Duration or RuleFact.BitrateKbps or RuleFact.Channels or RuleFact.SampleRate or RuleFact.Triangles or RuleFact.MemoryMiB or
        RuleFact.FreeGiB or RuleFact.GrowthMiB or RuleFact.ProjectMiB or RuleFact.Broken or RuleFact.DuplicateCount;
    public static bool Media(RuleFact field)=>field is RuleFact.Resolution or RuleFact.Width or RuleFact.Height or RuleFact.Duration or
        RuleFact.BitrateKbps or RuleFact.Channels or RuleFact.SampleRate;
    public static string[] Values(RuleFact field)=>field switch
    {
        RuleFact.Evidence=>Enum.GetNames<EvidenceKind>(),RuleFact.Kind=>Enum.GetNames<AssetKind>(),RuleFact.Git=>Enum.GetNames<GitCondition>(),
        RuleFact.Unity=>Enum.GetNames<UnityCondition>(),RuleFact.Risk=>Enum.GetNames<Risk>(),
        RuleFact.Diagnostic=>Enum.GetNames<Severity>(),RuleFact.OverBudget or RuleFact.GitOversize=>["true","false"],
        _=>[]
    };
    public static AssetKind[] Compatible(RuleFact field)=>field switch
    {
        RuleFact.Width or RuleFact.Height or RuleFact.Resolution=>[AssetKind.Texture,AssetKind.Video],
        RuleFact.Channels or RuleFact.SampleRate or RuleFact.BitrateKbps or RuleFact.Duration=>[AssetKind.Audio,AssetKind.Video],
        RuleFact.Triangles=>[AssetKind.Model],
        _=>[]
    };
    public static TestOp[] Operators(RuleFact field)=>field switch
    {
        RuleFact.All or RuleFact.Any=>[TestOp.Equal],
        RuleFact.Directory or RuleFact.Platform=>[TestOp.Equal,TestOp.NotEqual,TestOp.StartsWith,TestOp.Contains],
        _ when Number(field)=>[TestOp.Equal,TestOp.NotEqual,TestOp.Greater,TestOp.AtLeast,TestOp.Less,TestOp.AtMost],
        _=>[TestOp.Equal,TestOp.NotEqual]
    };
    public static IEnumerable<RuleTest> Nodes(RuleTest root)
    {
        yield return root;
        foreach(var child in root.Children??[])
            foreach(var test in Nodes(child))yield return test;
    }
    public static bool IsNumber(string value,out decimal result)=>decimal.TryParse(value,NumberStyles.AllowLeadingSign|
        NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out result);
    public static void Validate(RuleTest root)
    {
        int count=0;
        Walk(root,0,null);
        void Walk(RuleTest? test,int depth,AssetKind? scope)
        {
            if(test==null || depth>5 || ++count>48 || !Enum.IsDefined(test.Field) ||
                !Operators(test.Field).Contains(test.Operator))throw new EngineeringException("invalidTest");
            if(test.Group)
            {
                if(test.Value!="" || test.Children==null || test.Children.Length>48 ||
                    test.Children.Length==0 && (test.Field!=RuleFact.All || depth>0 || test.Not))
                    throw new EngineeringException("invalidTest");
                if(test.Field==RuleFact.All)
                    foreach(var kind in test.Children)
                        if(kind is { Field:RuleFact.Kind,Operator:TestOp.Equal,Not:false } && Known<AssetKind>(kind.Value))
                        {
                            var match=Enum.Parse<AssetKind>(kind.Value);
                            Guard.Require(scope==null || scope==match,"invalidTest");
                            scope=match;
                        }
                foreach(var child in test.Children)Walk(child,depth+1,scope);
                return;
            }
            Guard.Require(test.Children==null && (scope==null || Compatible(test.Field) is not {Length:>0} types ||
                types.Contains(scope.Value)),"invalidTest");
            Guard.Text(test.Value,180,true);
            if(Number(test.Field))
                Guard.Require(IsNumber(test.Value,out var n) && (n>=0 || test.Field==RuleFact.GrowthMiB),"invalidTest");
            else if(test.Field==RuleFact.Directory)
            {
                try{Guard.Path(test.Value.TrimEnd('/'));}
                catch(InvalidDataException ex){throw new EngineeringException("invalidTest",ex);}
            }
            else if(test.Field==RuleFact.Extension)
                Guard.Require(test.Value.TrimStart('.').Length is >=1 and <=32 &&
                    test.Value.TrimStart('.').All(c=>char.IsLetterOrDigit(c) || c is '-' or '_'),"invalidTest");
            else if(Values(test.Field) is {Length:>0} choices)Guard.Require(choices.Contains(test.Value),"invalidTest");
        }
    }
}

public sealed record AutomationFacts(string Path="",AssetKind? Resource=null,long? Bytes=null,int? Width=null,int? Height=null,
    double? Seconds=null,long? Bitrate=null,int? Channels=null,int? SampleRate=null,long? Triangles=null,long? EstimatedBytes=null,
    string? Platform=null,string[]? Tags=null,GitCondition? Git=null,UnityCondition? Unity=null,long? FreeBytes=null,
    Severity? Diagnostic=null,Risk? Risk=null,bool? OverBudget=null,long? Growth=null,long? ProjectBytes=null,
    bool? GitOversize=null,int? Broken=null,int? Duplicates=null,EvidenceKind? Evidence=null)
{
    public string? Value(RuleFact key)
    {
        static string? Size(long? n,decimal scale)=>n==null?null:(n.Value/scale).ToString("0.################",CultureInfo.InvariantCulture);
        object? value=key switch
        {
            RuleFact.Evidence=>Evidence,RuleFact.Kind=>Resource,RuleFact.Extension=>Path==""?null:System.IO.Path.GetExtension(Path).TrimStart('.'),
            RuleFact.SizeMiB=>Size(Bytes,Units.MiB),RuleFact.Width=>Width,RuleFact.Height=>Height,
            RuleFact.Resolution=>Width.HasValue && Height.HasValue?Math.Max(Width.Value,Height.Value):null,
            RuleFact.Duration=>Seconds,RuleFact.BitrateKbps=>Size(Bitrate,1000),RuleFact.Channels=>Channels,RuleFact.SampleRate=>SampleRate,
            RuleFact.Triangles=>Triangles,RuleFact.MemoryMiB=>Size(EstimatedBytes,Units.MiB),RuleFact.Platform=>Platform,
            RuleFact.Directory=>Path==""?null:RelativePath.Parent(Path),RuleFact.Tag=>Tags==null?null:string.Join(", ",Tags),
            RuleFact.Git=>Git,RuleFact.Unity=>Unity,RuleFact.FreeGiB=>Size(FreeBytes,1024*Units.MiB),RuleFact.Diagnostic=>Diagnostic,
            RuleFact.Risk=>Risk,RuleFact.OverBudget=>OverBudget,RuleFact.GrowthMiB=>Size(Growth,Units.MiB),
            RuleFact.ProjectMiB=>Size(ProjectBytes,Units.MiB),RuleFact.GitOversize=>GitOversize,
            RuleFact.Broken=>Broken,RuleFact.DuplicateCount=>Duplicates,_=>null
        };
        return value switch
        {
            null=>null,bool flag=>flag?"true":"false",double d=>d.ToString("0.################",CultureInfo.InvariantCulture),
            _=>Convert.ToString(value,CultureInfo.InvariantCulture)
        };
    }
}

public sealed record ConditionRecord(int Level,RuleFact Field,TestOp Operator,string Expected,string? Actual,bool Not,Decision Result);
public sealed record RuleDecision(string Path,Decision Result,ConditionRecord[] Tests,RuleStep[] Steps);

/// <summary>Three-valued evaluation. Missing evidence stays unknown under negation and never
/// authorizes an ELSE action on its own. The complete tree is recorded for dry runs and audits.</summary>
public static class RuleEvaluator
{
    public static RuleDecision Evaluate(AutomationRule rule,AutomationFacts data)
    {
        rule.Validate();
        return EvaluateValidated(rule,data);
    }
    internal static RuleDecision EvaluateValidated(AutomationRule rule,AutomationFacts data)
    {
        List<ConditionRecord> details=[];
        var decision=Read(rule.If,0);
        return new(data.Path,decision,[..details],decision switch
        {
            Decision.Matched=>rule.Then,Decision.NotMatched=>rule.Else??[],_=>[]
        });

        Decision Read(RuleTest node,int depth)
        {
            string? actual=null;
            int at=details.Count;
            details.Add(null!);
            Decision state;
            if(node.Group)
            {
                bool any=false,no=false,unknown=false;
                foreach(var sub in node.Children!)
                {
                    var value=Read(sub,depth+1);
                    any|=value==Decision.Matched;no|=value==Decision.NotMatched;unknown|=value==Decision.Unknown;
                }
                state=node.Field==RuleFact.All?no?Decision.NotMatched:unknown?Decision.Unknown:Decision.Matched:
                    any?Decision.Matched:unknown?Decision.Unknown:Decision.NotMatched;
            }
            else
            {
                actual=data.Value(node.Field);
                state=Test(node,actual,data);
            }
            if(node.Not && state!=Decision.Unknown)state=state==Decision.Matched?Decision.NotMatched:Decision.Matched;
            details[at]=new(depth,node.Field,node.Operator,node.Value,actual,node.Not,state);
            return state;
        }
    }
    static Decision Test(RuleTest node,string? actual,AutomationFacts facts)
    {
        if(actual==null)return Decision.Unknown;
        var types=RuleFields.Compatible(node.Field);
        if(types.Length>0 && (facts.Resource==null || !types.Contains(facts.Resource.Value)))return Decision.Unknown;
        string expected=node.Field switch
        {
            RuleFact.Extension=>node.Value.TrimStart('.'),RuleFact.Directory=>node.Value.TrimEnd('/'),_=>node.Value
        };
        int order;
        if(RuleFields.Number(node.Field))
        {
            if(!RuleFields.IsNumber(actual,out var measured) || !RuleFields.IsNumber(expected,out var threshold))return Decision.Unknown;
            order=measured.CompareTo(threshold);
        }
        else if(node.Field==RuleFact.Tag)order=facts.Tags!.Contains(expected,StringComparer.OrdinalIgnoreCase)?0:-1;
        else order=StringComparer.OrdinalIgnoreCase.Compare(actual,expected);
        bool match=node.Operator switch
        {
            TestOp.Equal=>order==0,TestOp.NotEqual=>order!=0,TestOp.Greater=>order>0,TestOp.AtLeast=>order>=0,
            TestOp.Less=>order<0,TestOp.AtMost=>order<=0,
            TestOp.StartsWith=>node.Field==RuleFact.Directory?order==0 || actual.StartsWith(expected+"/",StringComparison.OrdinalIgnoreCase):
                actual.StartsWith(expected,StringComparison.OrdinalIgnoreCase),
            TestOp.Contains=>actual.Contains(expected,StringComparison.OrdinalIgnoreCase),_=>false
        };
        return match?Decision.Matched:Decision.NotMatched;
    }
}
