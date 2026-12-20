using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

/// <summary>A review snapshot cannot be edited by changing the queue or settings after the dialog opens.</summary>
public sealed class MediaPlan
{
    public string Batch { get; }
    public OutputMode Mode { get; }
    public IReadOnlyList<MediaJob> Jobs { get; }
    public MediaSettings Settings { get; }
    public long EstimatedBytes { get; }
    public int Blocked => Jobs.Count(j=>j.Error!=null);
    internal Capabilities Engine { get; }
    int used;

    internal MediaPlan(string batch,OutputMode mode,MediaJob[] jobs,MediaSettings settings,Capabilities engine,long estimated)
    {
        Batch=batch;
        Mode=mode;
        Jobs=Array.AsReadOnly(jobs);
        Settings=settings;
        Engine=engine;
        EstimatedBytes=estimated;
    }

    internal void Claim(string? replacementConfirmation)
    {
        if(Mode==OutputMode.Replace && replacementConfirmation!=Batch)throw new MediaException("consent");
        if(Interlocked.Exchange(ref used,1)!=0)throw new MediaException("expired");
    }
}

public sealed class OutputPlanner(LocalState state, Func<string,long>? freeBytes=null)
{
    internal static string PartialName(string id,string extension)
    {
        if(!Guid.TryParseExact(id,"N",out _) || Formats.Category(extension)==null)throw new MediaException("unsafe");
        return $".atlas-media-{id}.pending.{extension}";
    }
    public string BackupPath(MediaJob job,bool create=false)
    {
        if(!Guid.TryParseExact(job.Id,"N",out _) || Formats.Category(Formats.Suffix(job.Source.Path))==null)
            throw new MediaException("unsafe");
        var root=SafeFileSystem.Child(state.Home,"OptimizerRecovery");
        if(create)Directory.CreateDirectory(root);
        return SafeFileSystem.Child(SafeFileSystem.Root(root),job.Id+Path.GetExtension(job.Source.Path));
    }
    internal static string FreeName(string root,string stem,string extension,HashSet<string>? taken=null)
    {
        for(int i=0;i<100000;i++)
        {
            var leaf=(i==0 ? stem : $"{stem} ({i+1})")+"."+extension;
            var path=SafeFileSystem.Child(root,leaf);
            if(taken?.Contains(path)==true || Path.Exists(path) || Path.Exists(path+".meta"))continue;
            taken?.Add(path);
            return path;
        }
        throw new MediaException("occupied");
    }

    public static long Estimate(MediaJob job)
    {
        var input=job.Source;
        var m=input.Info;
        var r=job.Options;
        double size;
        if(m.Family==Family.Image)size=m.PixelsCount*5d*Math.Max(1,m.Frames);
        else if(m.Family==Family.Audio)
            size=m.Duration>0?(r.Format is "flac" or "wav" ?
                m.Duration*Math.Max(m.Channels,2)*MediaRules.Rate(m,r)*4 :
                m.Duration*r.AudioKbps*150):input.Size*2d;
        else if(r.Codec is "FFV1" or "QTRLE")
            size=Math.Max(input.Size,m.Duration*Math.Max(1,m.Fps)*m.PixelsCount*4d);
        else if(r.Rate==RateControl.TargetSize)size=r.TargetMiB*Units.MiB*1.25;
        else if(r.Rate==RateControl.Bitrate && m.Duration>0)size=m.Duration*(r.VideoKbps+r.AudioKbps)*160;
        else size=Math.Max(input.Size*1.25,m.Duration*Math.Max(m.BitRate/8,1000000));
        return (long)Math.Clamp(size+Units.MiB,Units.MiB,long.MaxValue/16d);
    }
    static string Drive(string path)=>Path.GetPathRoot(path)!;
    public long Free(string path)=>freeBytes?.Invoke(path) ?? new DriveInfo(Drive(path)).AvailableFreeSpace;
    public void RequireSpace(string folder,long bytes,MediaSettings limits)
    {
        if(Free(folder)-limits.ReserveMiB*Units.MiB<bytes)throw new MediaException("space");
    }

    public MediaPlan Prepare(IEnumerable<MediaJob> candidates,OutputMode mode,MediaSettings limits,Capabilities engine,CancellationToken ct)
    {
        limits=limits.Validated();
        if(!Enum.IsDefined(mode))throw new MediaException("unsafe");
        var external=mode==OutputMode.External ? SafeFileSystem.Root(limits.Destination) : "";
        string batch=Guid.NewGuid().ToString("N");
        var ids=new HashSet<string>();
        var names=new HashSet<string>(RelativePath.Comparer);
        var volume=new Dictionary<string,long>(RelativePath.Comparer);
        var jobs=new List<MediaJob>();
        foreach(var next in candidates.OrderByDescending(x=>x.Priority).ThenBy(x=>x.Created))
        {
            ct.ThrowIfCancellationRequested();
            if(next.Status!=MediaStatus.Ready || !Guid.TryParseExact(next.Id,"N",out _) || !ids.Add(next.Id))
                throw new MediaException("expired");
            var source=next.Source;
            var job=next with { Mode=mode,Batch=batch,Output=null,Destination=null,Temp=null,Backup=null,TempIdentity=null,BackupIdentity=null,
                Error=null,Detail=null,Result=null,Elapsed=0,Warnings=MediaRules.Warnings(source,next.Options,mode).Distinct().ToArray() };
            try
            {
                MediaRules.Validate(source,next.Options,mode,engine,limits);
                var path=SafeFileSystem.ExistingFile(source.Path);
                var folder=mode==OutputMode.External?external:Path.GetDirectoryName(path)!;
                ProjectPaths.PermitOutput(path,source.Unity,folder,mode,state);
                if(mode==OutputMode.Replace && !names.Add(path))throw new MediaException("multiple");
                string output=mode==OutputMode.Replace ? path :
                    FreeName(folder,Path.GetFileNameWithoutExtension(path)+(mode==OutputMode.Sibling?"-atlas":""),
                        next.Options.Format,names);
                string temp=SafeFileSystem.Child(folder,PartialName(next.Id,next.Options.Format));
                SafeFileSystem.RequireVacant(temp);
                long estimate=Estimate(job);
                var drive=Drive(folder);
                long reserved=volume.GetValueOrDefault(drive);
                bool backup=mode==OutputMode.Replace;
                var home=Drive(state.Home);
                if(backup && RelativePath.Comparer.Equals(home,drive))estimate=checked(estimate+source.Size);
                RequireSpace(folder,checked(reserved+estimate),limits);
                if(backup && !RelativePath.Comparer.Equals(home,drive))
                {
                    long copies=checked(volume.GetValueOrDefault(home)+source.Size);
                    RequireSpace(state.Home,copies,limits);
                    volume[home]=copies;
                }
                volume[drive]=reserved+estimate;
                job=job with {Output=output,Temp=temp,Destination=folder};
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex) || ex is MediaException or OverflowException)
            {
                job=job with { Error=MediaException.Reason(ex) };
            }
            jobs.Add(job);
        }
        if(jobs.Count==0)throw new MediaException("empty-queue");
        return new(batch,mode,jobs.ToArray(),limits,engine,volume.Values.Sum());
    }
}
