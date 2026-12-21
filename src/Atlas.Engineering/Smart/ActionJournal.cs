using Atlas.Core;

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
        long now=Units.Now;
        var next=record with
        {
            State=state,Utc=now,Events=[..record.Events??[],new(now,state,record.Issue,record.RequestKey)],
            AppliedResults=state is ActionState.Applied or ActionState.EditorApplied && record.AppliedResults==null && record.Results.Length>0
                ?record.Results:record.AppliedResults
        };
        using var db=Open();
        string sql=insert?"INSERT INTO actions(id,project,utc,state,payload) VALUES($k,$p,$u,$s,$v)":
            "UPDATE actions SET utc=$u,state=$s,payload=$v WHERE project=$p AND id=$k AND state=$prior";
        using var command=db.Query(sql,null,("$k",next.Plan.Id),("$p",next.Plan.Project),("$u",next.Utc),
            ("$s",state.ToString()),("$v",Exchange.Pack(next)));
        if (!insert) command.Parameters.AddWithValue("$prior",record.State.ToString());
        Guard.Require(command.ExecuteNonQuery()==1,"journal");
        return next;
    }

    public int MarkInterrupted()
    {
        using var db=Open();
        using var q=db.Query("UPDATE actions SET state='Interrupted' WHERE state IN ('Applying','Restoring') ");
        int interrupted=q.ExecuteNonQuery();
        db.Execute("UPDATE actions SET state='Cancelled' WHERE state IN ('Preparing','Prepared')");
        return interrupted;
    }
}
