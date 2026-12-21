namespace Atlas.Engineering;

/// <summary>Local hints and disposable preview copies only. History, snapshots, backups and
/// original project files have their own preservation policies.</summary>
public sealed record AnalysisStorage(int CacheMiB=128,int CacheDays=90,int ComparisonMiB=8192,int AbandonedHours=24)
{
    public AnalysisStorage Validated()=>new(Math.Clamp(CacheMiB,0,2048),Math.Clamp(CacheDays,1,365),
        Math.Clamp(ComparisonMiB,0,8192),Math.Clamp(AbandonedHours,1,168));
}

public sealed partial class EngineeringStore
{
    const string StorageKey="analysis-storage.v1";
    public AnalysisStorage LoadStorage()=>Preference(0,StorageKey,new AnalysisStorage()).Validated();
    public void SaveStorage(AnalysisStorage value)=>SavePreference(0,StorageKey,value.Validated());
}

public sealed partial class ProjectVersions
{
    internal AnalysisStorage Storage()=>store.LoadStorage();
}
