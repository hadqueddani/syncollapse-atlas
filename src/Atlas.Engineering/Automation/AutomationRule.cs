using System.Text.Json;
using System.Text.Json.Serialization;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Engineering;

public enum AutomationEvent
{
    Manual,Registered,Opened,EditorClosed,FileAdded,FileChanged,FileRemoved,Imported,BuildFinished,
    BudgetExceeded,Duplicates,BrokenReferences,PackagesChanged,SettingsChanged,Converted,BackupFinished,
    Regression,Schedule,BeforeOptimization,Scanned
}

public enum RuleFact
{
    All,Any,Kind,Extension,SizeMiB,Resolution,Width,Height,Duration,BitrateKbps,Channels,SampleRate,
    Triangles,MemoryMiB,Platform,Directory,Tag,Git,Unity,FreeGiB,Diagnostic,Risk,OverBudget,
    GrowthMiB,ProjectMiB,GitOversize,Broken,DuplicateCount,Evidence
}
public enum TestOp { Equal,NotEqual,Greater,AtLeast,Less,AtMost,Contains,StartsWith }
public enum GitCondition { None,Clean,Modified,Conflict }
public enum UnityCondition { Open,Closed }
public enum AutoAction
{
    Notify,Diagnose,Scan,Backup,Snapshot,Queue,ConvertCopy,Report,Tag,Log,Recommend,Compare,
    Dependencies,OptimizeRequest,Review,InspectMedia
}
public enum AutoReport { Summary,Storage,Build,Performance,Dependencies,Comparison,Diagnostics }
public enum RuleOrigin { Local,Template,Imported }
public enum Decision { Matched,NotMatched,Unknown }
public enum RuleState { Running,Completed,Failed,Cancelled,Skipped,Interrupted,Simulated,Conflict,Timeout }
public enum AccessScope { ReadProject,ReadMedia,ReadGit,LocalCatalog,OutputFiles,Archive,Notification }

public sealed record RuleTest(RuleFact Field,TestOp Operator=TestOp.Equal,string Value="",bool Not=false,RuleTest[]? Children=null)
{
    public static RuleTest Always=>new(RuleFact.All,Children:[]);
    [JsonIgnore] public bool Group=>Field is RuleFact.All or RuleFact.Any;
}
public sealed record RuleStep(AutoAction Action,string Parameter="")
{
    [JsonIgnore] public bool NeedsOutput=>Action is AutoAction.ConvertCopy or AutoAction.Report or AutoAction.Backup;
    [JsonIgnore] public bool NeedsFile=>Action is AutoAction.ConvertCopy or AutoAction.Queue or AutoAction.InspectMedia;
    [JsonIgnore] public bool PerItem=>NeedsFile || Action is AutoAction.Review or AutoAction.OptimizeRequest;
    [JsonIgnore] public bool RetrySafe=>Action is AutoAction.Scan or AutoAction.Diagnose or AutoAction.Compare or
        AutoAction.Dependencies or AutoAction.InspectMedia or AutoAction.Recommend;
    [JsonIgnore] public AutomationEvent? Emits=>Action switch
    {
        AutoAction.Scan=>AutomationEvent.Scanned,
        AutoAction.Backup=>AutomationEvent.BackupFinished,
        AutoAction.ConvertCopy=>AutomationEvent.Converted,
        _=>null
    };
    [JsonIgnore] public AccessScope[] Permissions=>Action switch
    {
        AutoAction.Notify=>[AccessScope.Notification],
        AutoAction.Tag or AutoAction.Review or AutoAction.Log or AutoAction.OptimizeRequest=>[AccessScope.LocalCatalog],
        AutoAction.Queue or AutoAction.InspectMedia=>[AccessScope.ReadMedia,AccessScope.LocalCatalog],
        AutoAction.ConvertCopy=>[AccessScope.ReadMedia,AccessScope.OutputFiles,AccessScope.LocalCatalog],
        AutoAction.Backup=>[AccessScope.ReadProject,AccessScope.Archive,AccessScope.LocalCatalog],
        AutoAction.Report=>[AccessScope.ReadProject,AccessScope.OutputFiles],
        _=>[AccessScope.ReadProject,AccessScope.LocalCatalog]
    };
}

public sealed record AutomationRule(string Id,string Name,AutomationEvent When,RuleTest If,RuleStep[] Then,
    RuleStep[]? Else=null,bool Enabled=false,int Priority=50,int CooldownSeconds=30,int Retries=0,
    int TimeoutSeconds=900,RuleSchedule? Schedule=null,Availability Availability=Availability.Always,
    RuleOrigin Origin=RuleOrigin.Local)
{
    [JsonIgnore] public IEnumerable<RuleStep> Actions=>Then.Concat(Else??[]);
    public static string NewId()=>Guid.NewGuid().ToString("N");
    public AutomationRule CloneDisabled(string name)=>this with { Id=NewId(),Enabled=false,Name=name,Origin=RuleOrigin.Local };
    public AutomationRule Validate()
    {
        Guard.Text(Name,100,true);
        Guard.Require(Guid.TryParseExact(Id,"N",out _) && Id==Id.ToLowerInvariant() && Enum.IsDefined(When) &&
            Enum.IsDefined(Availability) && Enum.IsDefined(Origin) && Priority is >=0 and <=100 && CooldownSeconds is >=0 and <=604800 &&
            Retries is >=0 and <=5 && TimeoutSeconds is >=1 and <=86400 && Then is {Length:>0 and <=12} &&
            (Else==null || Else.Length<=12) && (When==AutomationEvent.Schedule)==(Schedule!=null),"invalidRule");
        Schedule?.Validate();
        RuleFields.Validate(If);
        foreach(var step in Actions)
        {
            if(step==null || !Enum.IsDefined(step.Action))throw new EngineeringException("invalidRule");
            Guard.Text(step.Parameter,200);
            Guard.Require(step.Action switch
            {
                AutoAction.Notify or AutoAction.Log or AutoAction.Review or AutoAction.OptimizeRequest=>true,
                AutoAction.Tag=>step.Parameter.Length is >0 and <=32 && step.Parameter.All(c=>char.IsLetterOrDigit(c) || c is '-' or '_' or ' ') &&
                    !string.IsNullOrWhiteSpace(step.Parameter),
                AutoAction.Report=>RuleFields.Known<AutoReport>(step.Parameter),
                AutoAction.ConvertCopy=>Presets.BuiltIn.Any(p=>p.Name==step.Parameter),
                _=>step.Parameter==""
            },"invalidAction");
            Guard.Require(!step.NeedsFile || When!=AutomationEvent.FileRemoved,"invalidAction");
            if(When==AutomationEvent.Registered)
                Guard.Require(!step.NeedsOutput && !step.NeedsFile,"registrationRule");
            if(When==AutomationEvent.BeforeOptimization)
                Guard.Require(step.Action is AutoAction.Snapshot or AutoAction.Log or AutoAction.Notify,"preflightRule");
        }
        return this;
    }
}

/// <summary>Strict, portable rule documents exclude all machine-local output paths and execution state.</summary>
public sealed record AutomationDocument(string Schema,int Version,AutomationRule[] Rules)
{
    static readonly JsonSerializerOptions Options=new(Exchange.Json)
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,
        WriteIndented=true,MaxDepth=20
    };
    public static AutomationRule[] Import(string file,CancellationToken ct)
    {
        using var input=Streams.Read(SafeFileSystem.ExistingFile(file));
        Guard.Require(input.Length is >0 and <=2*Units.MiB && Path.GetExtension(file).Equals(".json",StringComparison.OrdinalIgnoreCase),"invalidRule");
        ct.ThrowIfCancellationRequested();
        try
        {
            var document=JsonSerializer.Deserialize<AutomationDocument>(input,Options);
            if(document is not {Schema:"atlas.automation",Version:1,Rules.Length:>0 and <=128})
                throw new EngineeringException("invalidRule");
            return document.Rules.Select(rule=>
            {
                ct.ThrowIfCancellationRequested();
                if(rule==null)throw new EngineeringException("invalidRule");
                return rule.Validate() with {Id=AutomationRule.NewId(),Enabled=false,Origin=RuleOrigin.Imported};
            }).ToArray();
        }
        catch(JsonException ex){throw new EngineeringException("invalidRule",ex);}
    }
    public static Task<string> ExportAsync(MediaExchange exchange,string folder,IEnumerable<AutomationRule> rules,CancellationToken ct)
    {
        var data=rules.Take(129).Select(x=>x.Validate() with {Enabled=false}).ToArray();
        Guard.Require(data.Length is >0 and <=128,"invalidRule");
        var doc=new AutomationDocument("atlas.automation",1,data);
        var encoded=JsonSerializer.SerializeToUtf8Bytes(doc,Options);
        Guard.Require(encoded.Length<=2*Units.MiB,"invalidRule");
        return exchange.SaveReportAsync(folder,"Automation","json",(s,c)=>s.WriteAsync(encoded,c).AsTask(),ct);
    }
}
