using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Engineering;

public sealed record TextDetail(CodeReview? Code,SemanticReview Structure,bool Binary,bool Limited,string? LfsA,string? LfsB);
public sealed record PixelChanges(Frame Image,long Changed,long Count,double MeanDelta);
public sealed record ComparedFrames(Frame A,Frame B,PixelChanges? Pixels,double Seconds,bool Resized);

/// <summary>Time is absolute, shared by the two decoders. Errors are differences of decoded
/// BGRA samples, never claims about unconverted HDR, source channels or compression quality.</summary>
public sealed class ComparedMedia:IDisposable
{
    readonly ComparisonFiles files;
    readonly MediaViews views;
    readonly Capabilities engine;
    readonly string a,b;
    public MediaInfo A {get;}
    public MediaInfo B {get;}
    public Waveform? WaveA {get;internal set;}
    public Waveform? WaveB {get;internal set;}
    public double SeekEnd=>A.Family==Family.Audio?Math.Max(A.Duration,B.Duration):
        Math.Max(0,Math.Min(A.Duration,B.Duration)-.05);
    internal ComparedMedia(ComparisonFiles files,MediaViews views,Capabilities caps,string a,string b,MediaInfo x,MediaInfo y)
    {
        this.files=files;this.views=views;engine=caps;this.a=a;this.b=b;A=x;B=y;
    }

    public Task<ComparedFrames> SeekAsync(double seconds,CancellationToken ct)=>Task.Run(()=>files.Read(async()=>
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(double.IsFinite(seconds) && A.Family!=Family.Audio,"invalid");
        double time=Math.Clamp(seconds,0,SeekEnd);
        var x=await views.FrameAsync(a,A,engine,time,1920,ct);
        var y=await views.FrameAsync(b,B,engine,time,1920,ct);
        var resized=x.Width!=A.Width || y.Width!=B.Width || x.Height!=A.Height || y.Height!=B.Height;
        var pixels=A.Width==B.Width && A.Height==B.Height && x.Width==y.Width && x.Height==y.Height?
            DiffDetails.Difference(x,y,ct):null;
        return new ComparedFrames(x,y,pixels,time,resized);
    }),ct);

    public void Dispose()=>files.Dispose();
}

public sealed class DiffDetails(ProjectVersions versions,MediaViews views,MediaProbe probe,LocalState home,
    OutputPlanner planner,MediaStore settings)
{
    public Task<TextDetail> CodeAsync(ProjectComparison pair,VersionDelta file,bool ignoreSpaces,CancellationToken ct)=>Task.Run(async()=>
    {
        var a=await versions.TextAsync(pair.A,file.From,ct);
        var b=await versions.TextAsync(pair.B,file.To,ct);
        if(a.Text==null || b.Text==null)return new TextDetail(null,SemanticReview.Empty,a.Binary||b.Binary,
            a.Limited||b.Limited,a.Blob,b.Blob);
        var lines=TextComparison.Compare(a.Text,b.Text,ignoreSpaces,ct);
        var semantic=UnitySemanticDiff.Compare(file.Path,a.Text,b.Text,ct);
        return new TextDetail(lines,semantic,false,false,null,null);
    },ct);

    public static bool CanCompareMedia(VersionDelta row)=>row.From!=null && row.To!=null &&
        !row.Flags.HasFlag(FileDelta.LfsPointer) && Formats.Category(Formats.Suffix(row.From.Path)) is {} kind &&
        Formats.Category(Formats.Suffix(row.To.Path))==kind;

    public Task<ComparedMedia> MediaAsync(ProjectComparison pair,VersionDelta row,Capabilities caps,CancellationToken ct)=>Task.Run(async()=>
    {
        Guard.Require(CanCompareMedia(row),"unsupported");
        if(pair.A.Folder!="")SafeFileSystem.Separate(pair.A.Folder,home.Home);
        if(pair.B.Folder!="")SafeFileSystem.Separate(pair.B.Folder,home.Home);
        var files=new ComparisonFiles(home,planner,settings.Settings(),versions.Storage());
        try
        {
            string a=await files.Open(pair.A,row.From!,ct);
            string b=await files.Open(pair.B,row.To!,ct);
            return await files.Read(async()=>
            {
                var x=await probe.InspectAsync(a,caps,ct);
                var y=await probe.InspectAsync(b,caps,ct);
                Guard.Require(x.Family==y.Family,"unsupported");
                var media=new ComparedMedia(files,views,caps,a,b,x,y);
                if(x.Family==Family.Audio)
                {
                    media.WaveA=await views.WaveAsync(a,x,caps,ct);
                    media.WaveB=await views.WaveAsync(b,y,caps,ct);
                }
                return media;
            });
        }
        catch{files.Dispose();throw;}
    },ct);

    public static PixelChanges Difference(Frame a,Frame b,CancellationToken ct)
    {
        Guard.Require(a.Width==b.Width && a.Height==b.Height && a.Width>0 && a.Height>0 &&
            a.Bgra.Length==(long)a.Width*a.Height*4 && a.Bgra.Length==b.Bgra.Length,"invalid");
        var buffer=new byte[a.Bgra.Length];
        long changed=0,total=0;
        for(int i=0;i<buffer.Length;i+=4)
        {
            if((i&65535)==0)ct.ThrowIfCancellationRequested();
            int alpha=Math.Abs(a.Bgra[i+3]-b.Bgra[i+3]);
            int value=alpha;
            for(int j=i;j<i+3;j++)
            {
                int delta=Math.Abs(a.Bgra[j]-b.Bgra[j]);
                buffer[j]=(byte)Math.Max(alpha,delta);
                value+=delta;
            }
            buffer[i+3]=255;
            if(value>0)changed++;
            total+=value;
        }
        return new(new(buffer,a.Width,a.Height),changed,buffer.Length/4,total/(double)buffer.Length);
    }
}
