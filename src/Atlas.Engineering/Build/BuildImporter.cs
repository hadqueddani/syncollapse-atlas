using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public sealed class BuildImporter(EngineeringStore store)
{
    public Task<Capture> RegisterFolderAsync(Project project, string root, CancellationToken ct,
        IProgress<WorkProgress>? progress = null, bool hashFiles = false) => Task.Run(async () =>
    {
        root = SafeFileSystem.Root(root);
        Guard.Require(!RelativePath.Under(project.Root,root,true) &&
            !RelativePath.Under(root,SafeFileSystem.Child(project.Root,"Assets"),true) &&
            !RelativePath.Under(store.Database,root,true), "buildFolder");
        long total=0;
        int issues=0;
        HashSet<string> platforms = [];
        var gate = new ProgressGate(progress);
        using var write = new EngineeringStore.Writer(store,project.Id);
        foreach (var file in SafeFileSystem.Walk(root,ct,_=>issues++))
        {
            ct.ThrowIfCancellationRequested();
            string signature = "";
            if (hashFiles)
            {
                try
                {
                    signature = await Streams.HashAsync(SafeFileSystem.Child(root,file.Relative),ct);
                    SafeFileSystem.RequireUnchanged(root,file);
                }
                catch (Exception ex) when (SafeFileSystem.Recoverable(ex))
                { issues++; signature = ""; }
            }
            var row = new BuildPart("file",file.Relative,file.Bytes,Fingerprint:signature).Checked();
            write.Add("file", Exchange.Pack(row));
            total = checked(total+file.Bytes);
            string inferred = BuildClassification.PlatformFromName(file.Relative);
            if (inferred != "Unknown") platforms.Add(inferred);
            gate.Report("folder",write.Count,null,file.Relative,total);
        }
        Guard.Require(write.Count > 0,"buildFolder");
        gate.Report("folder",write.Count,write.Count,"",total,true);
        // Utc here is the time of observation. The build date and build configuration are unknown.
        return write.Publish(new("atlas.build",1,"header",Units.Now, platforms.Count==1 ? platforms.First() : "Unknown",
            "Folder", Label:Path.GetFileName(root),OutputBytes:total),issues,ct);
    },ct);

    public Task<Capture> ImportAsync(Project project,string file, CancellationToken ct,IProgress<WorkProgress>? progress=null) =>
        ReportImport.LoadAsync(store,project,file,EvidenceKind.Build,new BuildCheck(),ct,progress);

    sealed class BuildCheck : IRecordCheck
    {
        readonly HashSet<(string Kind,string Path,string Container,string Id)> unique = [];
        readonly HashSet<string> bundles = [];
        readonly HashSet<string> referenced = [];
        readonly Dictionary<string,string> pathsByGuid = [];
        long sum;
        int entries;
        public string Check(string kind, System.Text.Json.JsonElement json, CaptureHeader header)
        {
            var item = Exchange.Decode<BuildPart>(json).Checked();
            if (kind is "file" or "asset" or "bundle")
            {
                Guard.Require(unique.Add((kind,item.Path,kind=="asset"?item.Container:"",kind=="asset"?item.Id:"")), "repeated");
                entries++;
                sum = checked(sum+item.Bytes!.Value);
                if (kind=="bundle") bundles.Add(item.Path);
                if (kind=="asset" && item.Guid.Length>0)
                {
                    Guard.Require(!pathsByGuid.TryGetValue(item.Guid,out var former) || former==item.Path,"ambiguousGuid");
                    pathsByGuid[item.Guid]=item.Path;
                }
            }
            if (kind=="member") referenced.Add(item.Container);
            if (kind=="requires") referenced.Add(item.Path);
            return Exchange.Pack(item);
        }
        public void Finish()
        {
            Guard.Require(entries>0 && referenced.IsSubsetOf(bundles), "incomplete");
        }
    }
}
