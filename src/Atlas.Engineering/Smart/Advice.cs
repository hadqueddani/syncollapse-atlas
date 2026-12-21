using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Atlas.Core;

namespace Atlas.Engineering;

public sealed record Savings(long? Source=null,long? Local=null,long? Build=null,long? Cpu=null,long? Gpu=null)
{
    public long? For(OrderMetric metric)=>metric switch
    {
        OrderMetric.Source=>Source,OrderMetric.Local=>Local,OrderMetric.Build=>Build,
        OrderMetric.Cpu=>Cpu,OrderMetric.Gpu=>Gpu,_=>null
    };
    public static Savings Combine(IEnumerable<Savings> records)
    {
        var list=records.ToArray();
        return new(MemoryTotals.Known(list.Select(x=>x.Source)),MemoryTotals.Known(list.Select(x=>x.Local)),
            MemoryTotals.Known(list.Select(x=>x.Build)),MemoryTotals.Known(list.Select(x=>x.Cpu)),MemoryTotals.Known(list.Select(x=>x.Gpu)));
    }
}

public sealed record Signature(long Size,long Modified,string Hash,string Guid="",string MetaHash="",long MetaSize=0,long MetaModified=0);
public sealed record Suggestion(ChangeAction Action, string Value="",string Target="");
public sealed record Advice(string Id,Rule Rule,string Category,string[] Files,string Platform,string Evidence,string Current,
    Suggestion Suggestion,Execution Execution,EvidenceQuality Confidence,Risk Risk,Impact Quality,Effort Cost,
    Savings Savings,string[] Dependencies,double Priority,Signature? Signature=null,string ObjectKey="",string? Context=null,bool MoreDependencies=false,
    FrameSignal? Frame=null,GeometrySignal? Geometry=null)
{
    [JsonIgnore] public string Path => Files.FirstOrDefault()??"";
    [JsonIgnore] public bool OutputPath=>IsOutput(Rule,Current);
    internal static bool IsOutput(Rule rule,string current)=>rule is Rule.DuplicateOutput or Rule.BuildLimit or
        Rule.IdenticalBundles or Rule.ExternalDependency || rule==Rule.BuildRegression && current!=BuildMetric.Packed.ToString();
    [JsonIgnore] public bool Applicable => Execution is Execution.LocalReview or Execution.EditorReview;
    public static string Key(Rule rule,string key,string platform) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(rule+"\n"+platform+"\n"+key)))[..32];
}

public sealed record GitEvidence(string State,int Count=0,string Head="",string Fingerprint="",string[]? Paths=null);
public sealed record AnalysisBatch(long Project,long Scanned,long Utc,OptimizationProfile Profile,PlatformProfile Device,
    Advice[] Items,MemoryResult Memory,GitEvidence Git,bool HasBackup,long? BuildId,long? SessionId,string Revision, Savings? Before=null,bool Synthetic=false,
    AnalysisSources? Sources=null);

public static class Ranking
{
    // Utilities are normalized per metric. Units are never added across unlike quantities.
    static double Bytes(long? bytes)=>Math.Clamp(Math.Log2(1+Math.Max(0,bytes??0)/(double)Units.MiB)/10,0,1);
    public static double Score(Advice a,Weights weights)
    {
        var s=a.Savings;
        double benefit=weights.Source*Bytes(s.Source)+weights.Local*Bytes(s.Local)+weights.Build*Bytes(s.Build)+
            weights.Cpu*Bytes(s.Cpu)+weights.Gpu*Bytes(s.Gpu);
        double penalties=weights.Risk*(a.Risk is Risk.Unknown?1:(int)a.Risk/2d)+
            weights.Cost*(int)a.Cost/2d+weights.Quality*(int)a.Quality/2d;
        return Math.Round(100*(benefit+weights.Confidence*(int)a.Confidence/4d-penalties)/Math.Max(1,weights.Values().Sum()),3);
    }

    public static IOrderedEnumerable<Advice> Sort(IEnumerable<Advice> rows,OrderMetric order) => (order switch
    {
        OrderMetric.Priority=>rows.OrderByDescending(x=>x.Priority),
        OrderMetric.Cost=>rows.OrderBy(x=>x.Cost),
        OrderMetric.Quality=>rows.OrderBy(x=>x.Quality),
        OrderMetric.Risk=>rows.OrderBy(x=>x.Risk),
        OrderMetric.Confidence=>rows.OrderByDescending(x=>x.Confidence),
        OrderMetric.Path=>rows.OrderBy(x=>x.Path,StringComparer.OrdinalIgnoreCase),
        OrderMetric.Category=>rows.OrderBy(x=>x.Category,StringComparer.Ordinal),
        _=>rows.OrderByDescending(x=>x.Savings.For(order))
    }).ThenByDescending(x=>x.Priority).ThenBy(x=>x.Id,StringComparer.Ordinal);
}
