using System.Text;
using System.Text.Json.Serialization;
using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Engineering;

public sealed record AutomationRequest(string Id,string Run,long Project,long Utc,string Path,AutoAction Action,string Note);
public sealed record ActionLog(RuleStep Step,string[] Paths,RuleState State,int Attempts,long ElapsedMs,
    string Reason="",string Result="",string Output="");
public sealed record RunHeader(string Id,long Project,string Rule,string Name,AutomationEvent Event,long Utc,
    RuleState State,long ElapsedMs,string Reason,int Files);
public sealed record AutomationRun(string Id,long Project,string Rule,string Name,AutomationEvent Event,long Utc,string Batch,
    string[] Lineage,RuleState State,RuleDecision[] Decisions,AccessScope[] Permissions,ActionLog[] Actions,
    long ElapsedMs=0,string Reason="",bool Enabled=true)
{
    [JsonIgnore] public int Files=>Decisions.Count(x=>x.Path!="");
    [JsonIgnore] public RunHeader Header=>new(Id,Project,Rule,Name,Event,Utc,State,ElapsedMs,Reason,Files);
}

public sealed partial class EngineeringStore
{
    internal void StartRun(AutomationRun record,AutomationRule rule)
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        if(record.State==RuleState.Running)
        {
            using var update=db.Query("UPDATE rules SET last=$now WHERE project=$p AND key=$key AND payload=$v",tx,
                ("$now",record.Utc),("$p",rule.When==AutomationEvent.Registered?0:record.Project),("$key",rule.Id),("$v",Exchange.Pack(rule)));
            Guard.Require(rule.Enabled && update.ExecuteNonQuery()==1,"stale");
        }
        string data=Exchange.Pack(record);
        Guard.Require(Encoding.UTF8.GetByteCount(data)<=8*Units.MiB,"largeReport");
        db.Execute("INSERT INTO runs VALUES($id,$p,$r,$n,$e,$t,$s,$ms,$reason,$count,$cost,$v)",tx,
            ("$id",record.Id),("$p",record.Project),("$r",record.Rule),("$n",record.Name),("$e",(int)record.Event),
            ("$t",record.Utc),("$s",(int)record.State),("$ms",record.ElapsedMs),("$reason",record.Reason),
            ("$count",record.Files),("$cost",Encoding.UTF8.GetByteCount(data)),("$v",data));
        tx.Commit();
    }

    internal void UpdateRun(AutomationRun record)
    {
        using var db=Open();
        var data=Exchange.Pack(record);
        using var update=db.Query("""
            UPDATE runs SET state=$s,elapsed=$ms,reason=$why,cost=$cost,payload=$v
            WHERE key=$id AND project=$p AND state=$running
            """,null,("$id",record.Id),("$p",record.Project),("$running",(int)RuleState.Running),
            ("$s",(int)record.State),("$ms",record.ElapsedMs),("$why",record.Reason),("$cost",Encoding.UTF8.GetByteCount(data)),("$v",data));
        Guard.Require(update.ExecuteNonQuery()==1,"stale");
    }

    public RunHeader[] Runs(long project,CancellationToken ct,int limit=2000,long? since=null)
    {
        using var db=Open();
        using var q=db.Query("""
            SELECT key,rule,name,event,utc,state,elapsed,reason,count FROM runs
            WHERE project=$p AND utc>=$t ORDER BY utc DESC,rowid DESC LIMIT $l
            """,null,("$p",project),("$t",since??0),("$l",Math.Clamp(limit,1,50000)));
        using var r=q.ExecuteReader();
        List<RunHeader> rows=[];
        while(r.Read())
        {
            ct.ThrowIfCancellationRequested();
            rows.Add(new(r.GetString(0),project,r.GetString(1),r.GetString(2),(AutomationEvent)r.GetInt32(3),
                r.GetInt64(4),(RuleState)r.GetInt32(5),r.GetInt64(6),r.GetString(7),r.GetInt32(8)));
        }
        return [..rows];
    }

    public AutomationRun RunDetail(long project,string id)
    {
        using var db=Open();
        using var q=db.Query("SELECT payload,state,reason FROM runs WHERE key=$key AND project=$p",null,("$key",id),("$p",project));
        using var r=q.ExecuteReader();
        Guard.Require(r.Read(),"stale");
        return Exchange.Read<AutomationRun>(r.GetString(0)) with {State=(RuleState)r.GetInt32(1),Reason=r.GetString(2)};
    }

    internal void PruneRuns(long project,AutomationPolicy policy)
    {
        policy.Validate();
        using var db=Open();
        // Only finished log entries are subject to the user-configured retention policy.
        // Requests, backups, exported files, captures and snapshots are separate.
        db.Execute("""
            WITH ranked AS (
              SELECT key,row_number() OVER newest AS n,sum(cost+length(name)+128) OVER newest AS bytes
              FROM runs WHERE project=$p AND state<>$state
              WINDOW newest AS (ORDER BY utc DESC,rowid DESC)
            )
            DELETE FROM runs WHERE key IN (SELECT key FROM ranked WHERE n>$n OR (n>1 AND bytes>$b))
            """,null,("$p",project),("$state",(int)RuleState.Running),("$n",policy.History),("$b",policy.HistoryMiB*Units.MiB));
    }

    public int RecoverAutomations()
    {
        using var db=Open();
        using var update=db.Query("""
            UPDATE runs SET state=$s,reason='interrupted' WHERE state=$r
            """,null,("$s",(int)RuleState.Interrupted),("$r",(int)RuleState.Running));
        return update.ExecuteNonQuery();
    }

    public AutomationRequest[] Requests(long project,CancellationToken ct)
    {
        using var db=Open();
        using var q=db.Query("SELECT payload FROM requests WHERE project=$p ORDER BY utc DESC,key",null,("$p",project));
        using var r=q.ExecuteReader();
        List<AutomationRequest> items=[];
        while(r.Read()){ct.ThrowIfCancellationRequested();items.Add(Exchange.Read<AutomationRequest>(r.GetString(0)));}
        return [..items];
    }

    internal int RequestReview(long project,string run,ActionPlan plan,AutomationPolicy policy,CancellationToken ct)
    {
        var step=plan.Step;
        Guard.Require(step.Action is AutoAction.Review or AutoAction.OptimizeRequest or AutoAction.Queue,"invalidAction");
        string[] paths=plan.Paths.Length==0?[""]:plan.Paths;
        return SaveRequests(project,run,paths.Select(p=>(p,step.Action,step.Parameter)),policy,ct);
    }

    internal int Recommendations(long project,string run,Advice[] choices,AutomationPolicy policy,CancellationToken ct)=>
        SaveRequests(project,run,choices.Select(a=>(a.Path,AutoAction.Recommend,a.Rule.ToString())),policy,ct);

    int SaveRequests(long project,string run,IEnumerable<(string,AutoAction,string)> rows,AutomationPolicy policy,CancellationToken ct)
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        int created=0;
        foreach(var (path,action,note) in rows)
        {
            ct.ThrowIfCancellationRequested();
            if(path!="")Guard.Path(path);
            var request=new AutomationRequest(AutomationRule.NewId(),run,project,Units.Now,path,action,note);
            using var q=db.Query("INSERT OR IGNORE INTO requests VALUES($p,$k,$t,$path,$a,$v)",tx,
                ("$p",project),("$k",request.Id),("$t",request.Utc),("$path",path),("$a",(int)action),
                ("$v",Exchange.Pack(request)));
            created+=q.ExecuteNonQuery();
        }
        using var count=db.Query("SELECT count(*) FROM requests WHERE project=$p",tx,("$p",project));
        Guard.Require((long)count.ExecuteScalar()!<=policy.QueueLimit,"queueLimit");
        ct.ThrowIfCancellationRequested();
        tx.Commit();
        return created;
    }

    public void Acknowledge(AutomationRequest request)
    {
        using var db=Open();
        using var q=db.Query("DELETE FROM requests WHERE key=$k AND project=$p AND payload=$v",null,
            ("$k",request.Id),("$p",request.Project),("$v",Exchange.Pack(request)));
        Guard.Require(q.ExecuteNonQuery()==1,"stale");
    }
}
