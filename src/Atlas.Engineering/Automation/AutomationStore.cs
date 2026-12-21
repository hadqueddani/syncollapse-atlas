using Atlas.Core;
using Atlas.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Atlas.Engineering;

public sealed record AutomationPolicy(string Output="",int History=1000,int HistoryMiB=64,int DebounceMs=1200,
    int PerMinute=30,int Batch=64,int Depth=4,int QueueLimit=2000,int PollSeconds=5,bool Paused=false)
{
    public void Validate()
    {
        Guard.Text(Output,4096);
        Guard.Require(History is >=10 and <=50000 && HistoryMiB is >=8 and <=4096 && DebounceMs is >=100 and <=60000 &&
            PerMinute is >=1 and <=600 && Batch is >=1 and <=128 && Depth is >=1 and <=8 &&
            QueueLimit is >=10 and <=20000 && PollSeconds is >=2 and <=900,"budget");
    }
    public string ValidateOutput(Project project,string home)
    {
        Guard.Require(Output!="","automationOutput");
        var destination=SafeFileSystem.Root(Output);
        SafeFileSystem.Separate(home,destination);
        SafeFileSystem.Separate(project.Root,destination);
        Guard.Require(Atlas.Optimizer.ProjectPaths.UnityRoot(destination)==null &&
            !Atlas.Optimizer.ProjectPaths.Reserved(destination,home),"automationOutput");
        return destination;
    }
}
public sealed record ScheduledRule(AutomationRule Rule,long Last=0,long Due=0);
public sealed record RuleBook(AutomationPolicy Policy,ScheduledRule[] Entries);

public sealed partial class EngineeringStore
{
    public RuleBook Rules(long project,bool seed=false,bool spanish=false,long? utc=null)
    {
        using var db=Open();
        if(seed)
        {
            using var tx=db.BeginTransaction();
            using var create=db.Query("INSERT OR IGNORE INTO automation VALUES($p,$t,$v)",tx,("$p",project),
                ("$t",utc??Units.Now),("$v",Exchange.Pack(new AutomationPolicy())));
            if(create.ExecuteNonQuery()==1)
                foreach(var rule in RuleTemplates.Presets(spanish))InsertRule(db,tx,project,rule.Validate(),0);
            tx.Commit();
        }
        using var read=db.BeginTransaction(deferred:true);
        var entries=ReadRules(db,read,project);
        // Registration happens before a new project can have any local rules. These
        // explicitly reviewed catalog rules are visible in every project's editor.
        if(project>0)entries=[..entries,..ReadRules(db,read,0)];
        return new(Policy(db,read,project),entries);
    }

    public void SaveAutomationPolicy(Project project,AutomationPolicy policy)
    {
        policy.Validate();
        if(policy.Output!="")policy.ValidateOutput(project,Path.GetDirectoryName(Database)!);
        using var db=Open();
        using var update=db.Query("UPDATE automation SET policy=$v WHERE project=$p",null,("$p",project.Id),
            ("$v",Exchange.Pack(policy)));
        Guard.Require(update.ExecuteNonQuery()==1,"stale");
    }

    static AutomationPolicy Policy(SqliteConnection db,SqliteTransaction tx,long project)
    {
        using var select=db.Query("SELECT policy FROM automation WHERE project=$p",tx,("$p",project));
        var value=select.ExecuteScalar() is string raw?Exchange.Read<AutomationPolicy>(raw):new();
        value.Validate();
        return value;
    }

    static ScheduledRule[] ReadRules(SqliteConnection db,SqliteTransaction tx,long project)
    {
        using var get=db.Query("SELECT payload,last,due FROM rules WHERE project=$p ORDER BY key LIMIT 257",tx,("$p",project));
        using var r=get.ExecuteReader();
        List<ScheduledRule> rows=[];
        while(r.Read())
        {
            Guard.Require(rows.Count<256,"ruleLimit");
            var item=Exchange.Read<AutomationRule>(r.GetString(0)).Validate();
            rows.Add(new(item,r.GetInt64(1),r.GetInt64(2)));
        }
        return [..rows.OrderByDescending(x=>x.Rule.Priority).ThenBy(x=>x.Rule.Name,StringComparer.OrdinalIgnoreCase)];
    }

    static void InsertRule(SqliteConnection db,SqliteTransaction tx,long project,AutomationRule rule,long due)
    {
        db.Execute("""
            INSERT INTO rules(project,key,payload,due) VALUES($p,$i,$v,$d)
            ON CONFLICT(project,key) DO UPDATE SET payload=excluded.payload,due=excluded.due
            """,tx,("$p",project),("$i",rule.Id),("$v",Exchange.Pack(rule)),("$d",due));
    }

    public void SaveRules(long project,AutomationRule[] incoming,bool reviewed,CancellationToken ct,long? utc=null)
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(incoming.Length is >0 and <=128,"ruleLimit");
        using var db=Open();
        using var tx=db.BeginTransaction();
        Guard.Require(project>0,"projectMismatch");
        var map=ReadRules(db,tx,project).Concat(ReadRules(db,tx,0)).ToDictionary(x=>x.Rule.Id);
        HashSet<string> changed=[];
        foreach(var rule in incoming)
        {
            ct.ThrowIfCancellationRequested();
            rule.Validate();
            Guard.Require(changed.Add(rule.Id),"repeated");
            var old=map.GetValueOrDefault(rule.Id);
            if(rule.Enabled)Guard.Require(reviewed && (rule.Origin!=RuleOrigin.Imported || old?.Rule.Origin==RuleOrigin.Imported),"confirm");
            if(old!=null)Guard.Require(rule.Origin==old.Rule.Origin,"stale");
            long due=rule.Enabled && rule.Schedule!=null?
                old is { Rule.Enabled:true } && old.Rule.Schedule==rule.Schedule?old.Due:rule.Schedule.Next(utc??Units.Now)??0:0;
            map[rule.Id]=new(rule,old?.Last??0,due);
            long Scope(AutomationRule r)=>r.When==AutomationEvent.Registered?0:project;
            long scope=Scope(rule);
            Guard.Require(map.Values.Count(r=>Scope(r.Rule)==scope)<=256,"ruleLimit");
            if(old!=null && Scope(old.Rule)!=scope)
                db.Execute("DELETE FROM rules WHERE project=$p AND key=$i",tx,("$p",Scope(old.Rule)),("$i",rule.Id));
            InsertRule(db,tx,scope,rule,due);
        }
        if(incoming.Any(x=>x.Enabled))Guard.Require(RulePlanner.Cycles(map.Values.Select(x=>x.Rule)).Count==0,"ruleCycle");
        ct.ThrowIfCancellationRequested();tx.Commit();
    }

    public void DeleteRule(long project,AutomationRule reviewed,bool confirmed)
    {
        Guard.Require(confirmed,"confirm");
        using var db=Open();
        using var remove=db.Query("DELETE FROM rules WHERE project=$p AND key=$i AND payload=$v",null,
            ("$p",reviewed.When==AutomationEvent.Registered?0:project),("$i",reviewed.Id),("$v",Exchange.Pack(reviewed)));
        Guard.Require(remove.ExecuteNonQuery()==1,"stale");
    }

    internal bool Advance(long project,ScheduledRule scheduled,long next)
    {
        using var db=Open();
        using var update=db.Query("UPDATE rules SET due=$next WHERE project=$p AND key=$i AND payload=$v AND due=$old",
            null,("$p",project),("$i",scheduled.Rule.Id),("$v",Exchange.Pack(scheduled.Rule)),("$old",scheduled.Due),("$next",next));
        return update.ExecuteNonQuery()==1;
    }
}
