using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Engineering;

public sealed class UnityBuildRequest
{
    public Project Project {get;}
    public string Output {get;}
    public string Editor {get;}
    public bool CleanBuildCache {get;}
    public string ApprovalId {get;}=Guid.NewGuid().ToString("N");
    internal UnityBuildRequest(Project project,string parent,string editor,bool cleanBuildCache=false)
    {
        Project=project;
        Editor=editor;
        CleanBuildCache=cleanBuildCache;
        Output=SafeFileSystem.NewDirectory(parent,"Atlas-build-"+ApprovalId);
        SafeFileSystem.Separate(project.Root,Output);
    }
}

/// <summary>One reviewed Windows rebuild. No target switch, extra packages or script supplied by a report.</summary>
public sealed class UnityRebuild(AtlasDatabase db,EditorLocator editors,ProjectProbe probe,BuildImporter importer)
{
    public Task<UnityBuildRequest> PrepareAsync(Project project,string parent,Preferences settings,CancellationToken ct,bool cleanBuildCache=false)=>
        Task.Run(()=>
        {
            ct.ThrowIfCancellationRequested();
            var info=Check(project);
            var exe=editors.Locate(info.Version,settings.EditorRoot)??throw new EngineeringException("buildEditor");
            return new UnityBuildRequest(project,parent,exe,cleanBuildCache);
        },ct);

    ProjectInfo Check(Project p)
    {
        var info=probe.Inspect(p.Root);
        var known=db.Get(p.Id);
        Guard.Require(known!=null && known.Root==p.Root && !known.Archived && !p.Archived &&
            info.Complete && info.Version==p.Info.Version && info.Version==known.Info.Version,"stale");
        Guard.Require(!SafeFileSystem.EditorActive(info.Root),"editorOpen");
        Guard.Require(CompanionInstalled(info.Root),"buildPackage");
        return info;
    }

    internal static bool CompanionInstalled(string root)
    {
        const string key="com.syncollapse.atlas";
        try
        {
            string embedded=SafeFileSystem.Child(root,"Packages/"+key+"/package.json");
            if(File.Exists(embedded))
            {
                using var meta=JsonDocument.Parse(Streams.Text(embedded,128*1024,true));
                return meta.RootElement.ValueKind==JsonValueKind.Object && meta.RootElement.TryGetProperty("name",out var name)
                    && name.ValueKind==JsonValueKind.String && name.GetString()==key;
            }
            using var manifest=JsonDocument.Parse(Streams.Text(SafeFileSystem.Child(root,"Packages/manifest.json"),1024*1024,true));
            return manifest.RootElement.ValueKind==JsonValueKind.Object &&
                manifest.RootElement.TryGetProperty("dependencies",out var deps) && deps.ValueKind==JsonValueKind.Object &&
                deps.TryGetProperty(key,out var reference) && reference.ValueKind==JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(reference.GetString());
        }
        catch(Exception ex) when(ex is JsonException || SafeFileSystem.Recoverable(ex)){return false;}
    }

    internal static void Arguments(ProcessStartInfo start,string folder,bool cleanBuildCache=false)
    {
        start.CreateNoWindow=true;
        start.UseShellExecute=false;
        foreach(var arg in new[]{"-batchmode","-quit","-executeMethod","Syncollapse.Atlas.AtlasBuilds.RunBatch",
            "-atlasBuildFolder",folder,"-logFile",SafeFileSystem.Child(folder,"Editor.log")})start.ArgumentList.Add(arg);
        if(cleanBuildCache)start.ArgumentList.Add("-atlasCleanBuildCache");
    }

    public Task<Capture> RunAsync(UnityBuildRequest request,string approval,Preferences settings,CancellationToken ct,
        IProgress<WorkProgress>? progress=null)=>Task.Run(async()=>
    {
        Guard.Require(request.ApprovalId==approval,"unsafe");
        ct.ThrowIfCancellationRequested();
        var p=request.Project;
        var info=Check(p);
        var start=editors.Prepare(info,settings.EditorRoot);
        Guard.Require(RelativePath.Comparer.Equals(start.FileName,request.Editor),"buildEditor");
        var folder=SafeFileSystem.Root(request.Output,false);
        SafeFileSystem.Separate(p.Root,folder);
        SafeFileSystem.RequireVacant(folder);
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        folder=SafeFileSystem.Root(folder);
        Guard.Require(!Directory.EnumerateFileSystemEntries(folder).Any(),"buildFolder");
        Arguments(start,folder,request.CleanBuildCache);
        ct.ThrowIfCancellationRequested();
        using var process=Process.Start(start)??throw new EngineeringException("buildFailed");
        progress?.Report(new("build",0,Item:"Unity "+info.Version+"  ·  "+Path.GetFileName(folder)));
        try {await process.WaitForExitAsync(ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested)
        {
            // The companion checks this flag before entering BuildPipeline. A running
            // Unity build must finish on its own to avoid unsafe termination during serialization.
            try
            {
                using var marker=new FileStream(SafeFileSystem.Child(SafeFileSystem.Root(folder),"cancel.request"),
                    FileMode.CreateNew,FileAccess.Write,FileShare.Read);
            }
            catch(Exception e) when(SafeFileSystem.Recoverable(e)){}
            throw new EngineeringException("buildDetached");
        }
        ct.ThrowIfCancellationRequested();
        var report=SafeFileSystem.Child(SafeFileSystem.Root(folder),"BuildReport.json");
        Guard.Require(process.ExitCode==0 && File.Exists(report) && File.Exists(SafeFileSystem.Child(folder,"Player/AtlasPlayer.exe")),"buildFailed");
        Guard.Require(db.Get(p.Id)?.Root==p.Root,"stale");
        return await importer.ImportPlayerAsync(p,report,ct,progress);
    },ct);
}
