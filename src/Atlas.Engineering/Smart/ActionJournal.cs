using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Engineering;

public enum ActionState
{
    Preparing, Prepared, Cancelled, Applying, Applied, Restoring, Restored, PartlyRestored, Failed,
    Interrupted, NeedsReview, AwaitingEditor, AwaitingUndo, EditorApplied, EditorFailed
}
public sealed record ActionSummary(string Id,long Project,long Utc,ActionState State);
public sealed record ChangeEvidence(string Path,string Before,string After,long? ActualLocal=null,
    string MetaHash="",bool? GuidIntact=null,bool? SameReferences=null,int? ImportErrors=null,
    long? NativeBefore=null,long? NativeAfter=null,bool Reverted=false,string[]? References=null);
public sealed record ActionEvent(long Utc,ActionState State,string Issue,string RequestKey);
public sealed record ActionRecord(OptimizationPlan Plan,string RootKey,ActionState State,long Utc,ChangeEvidence[] Results,
    long BackedUp=0,string Issue="",string Request="",string RequestKey="",string[]? UndoPaths=null,long Expires=0,
    ActionEvent[]? Events=null,ChangeEvidence[]? AppliedResults=null)
{
    public ActionSummary Summary => new(Plan.Id,Plan.Project,Utc,State);
    public long? ActualLocal => MemoryTotals.Known(Results.Select(r=>r.ActualLocal));
}

public sealed partial class EngineeringStore
{
    public IReadOnlyList<ActionSummary> HistoryOfActions(long project,int limit=500,int skip=0)
    {
        using var db=Open();
        using var q=db.Query("SELECT id,utc,state FROM actions WHERE project=$p ORDER BY utc DESC LIMIT $n OFFSET $s",
            null,("$p",project),("$n",Math.Clamp(limit,1,2000)),("$s",Math.Max(skip,0)));
        using var reader=q.ExecuteReader();
        List<ActionSummary> rows=[];
        while (reader.Read()) rows.Add(new(reader.GetString(0),project,reader.GetInt64(1),Enum.Parse<ActionState>(reader.GetString(2))));
        return rows;
    }

    public ActionRecord Action(long project,string id)
    {
        Guard.Require(Guid.TryParseExact(id,"N",out _),"journal");
        using var db=Open();
        using var q=db.Query("SELECT payload,state FROM actions WHERE project=$p AND id=$k",null,("$p",project),("$k",id));
        using var r=q.ExecuteReader();
        if (!r.Read()) throw new EngineeringException("journal");
        var result=Exchange.Read<ActionRecord>(r.GetString(0));
        Guard.Require(result.Plan.Id==id && result.Plan.Project==project,"journal");
        return result with {State=Enum.Parse<ActionState>(r.GetString(1))};
    }

    internal ActionRecord Record(ActionRecord record,ActionState state,bool insert=false)
    {
        using var db=Open();
        return Persist(db,null,record,state,insert);
    }

    static ActionRecord Persist(SqliteConnection db,SqliteTransaction? tx,ActionRecord record,ActionState state,bool insert=false)
    {
        long now=Units.Now;
        var next=record with
        {
            State=state,Utc=now,Events=[..record.Events??[],new(now,state,record.Issue,record.RequestKey)],
            AppliedResults=state is ActionState.Applied or ActionState.EditorApplied && record.AppliedResults==null && record.Results.Length>0
                ?record.Results:record.AppliedResults
        };
        string sql=insert?"INSERT INTO actions(id,project,utc,state,payload) VALUES($k,$p,$u,$s,$v)":
            "UPDATE actions SET utc=$u,state=$s,payload=$v WHERE project=$p AND id=$k AND state=$prior";
        using var command=db.Query(sql,tx,("$k",next.Plan.Id),("$p",next.Plan.Project),("$u",next.Utc),
            ("$s",state.ToString()),("$v",Exchange.Pack(next)));
        if (!insert) command.Parameters.AddWithValue("$prior",record.State.ToString());
        Guard.Require(command.ExecuteNonQuery()==1,"journal");
        return next;
    }

    // Called after acquiring the workspace lock. Reflect the restart in the event stream, the
    // materialized status and its timestamp in one commit. Never abandon a live Editor request.
    public int MarkInterrupted()
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        using var q=db.Query("""
            SELECT project,id,state,payload FROM actions
            WHERE state IN ('Applying','Restoring','Preparing','Prepared') LIMIT 1
            """,tx);
        int interrupted=0;
        while(true)
        {
            long project;
            string id,raw;
            ActionState state;
            using(var r=q.ExecuteReader())
            {
                if(!r.Read())break;
                project=r.GetInt64(0); id=r.GetString(1);
                state=Enum.Parse<ActionState>(r.GetString(2)); raw=r.GetString(3);
            }
            bool active=state is ActionState.Applying or ActionState.Restoring;
            try
            {
                var job=Exchange.Read<ActionRecord>(raw);
                Guard.Require(job.Plan?.Id==id && job.Plan.Project==project && job.State==state,"journal");
                Persist(db,tx,job,active?ActionState.Interrupted:ActionState.Cancelled);
                if(active)interrupted++;
            }
            catch(Exception e) when(e is System.Text.Json.JsonException or EngineeringException)
            {
                // Quarantine only the unreadable entry. Retain its exact original payload for recovery.
                db.Execute("UPDATE actions SET state='NeedsReview' WHERE project=$p AND id=$k",tx,
                    ("$p",project),("$k",id));
                interrupted++;
            }
        }
        tx.Commit();
        return interrupted;
    }
}
