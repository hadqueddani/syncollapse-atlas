using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public sealed record Waveform(float[] Peaks,SoundAnalysis Statistics);

public sealed class MediaViews(ToolProcess tools)
{
    static string Time(double seconds)=>Math.Max(0,seconds).ToString("0.######",CultureInfo.InvariantCulture);
    public async Task<Frame> FrameAsync(string path,MediaInfo info,Capabilities caps,double seconds,int edge,CancellationToken ct)
    {
        path=SafeFileSystem.ExistingFile(path);
        edge=Math.Clamp(edge,64,1920);
        if(info.Family==Family.Image && NativeImages.CanRead(info.Format) && info.Frames==1 && info.Depth<=8)
            return await Task.Run(()=>NativeImages.Preview(path,edge,64*1024*1024L,ct),ct);
        if(info.Width<=0 || info.Height<=0)throw new MediaException("format");
        var (w,h)=NativeImages.Fit(info.Width,info.Height,edge);
        var payload=new byte[checked(w*h*4)];
        List<string> args=["-v","error","-nostdin","-threads","1","-filter_threads","1"];
        if(seconds>0 && info.Duration>0)args.AddRange(["-ss",Time(Math.Min(seconds,Math.Max(0,info.Duration-.05)))]);
        args.AddRange([..LocalInput.Read(path,info),"-map","0:V:0","-an","-frames:v","1","-vf",$"scale={w}:{h}:flags=bicubic",
            "-pix_fmt","bgra","-threads","1","-f","rawvideo","pipe:1"]);
        var result=await tools.RunAsync(caps.RequireTool(),args,ct,TimeSpan.FromSeconds(30),read:async (s,c)=>
        {
            await s.ReadExactlyAsync(payload,c);
            await s.CopyToAsync(Stream.Null,c);
        });
        result.Require("preview");
        return new(payload,w,h);
    }

    public async Task<Waveform> WaveAsync(string path,MediaInfo info,Capabilities caps,CancellationToken ct)
    {
        const int rate=8000,block=80;
        int blocks=(int)Math.Clamp(Math.Ceiling(info.Duration*100),1,int.MaxValue);
        var bins=new float[Math.Clamp(blocks,1,512)];
        int count=0,silentStart=-1,gaps=0;
        long samples=0;
        double silent=0,leading=0,trailing=0,peak=0,first=-1;
        void FinishGap(bool end)
        {
            if(silentStart<0)return;
            double seconds=Math.Max(0,(samples-silentStart*(double)block)/rate);
            if(seconds>=.35)
            {
                if(first<0)first=silentStart*.01;
                gaps++;
                silent+=seconds;
                if(silentStart==0)leading=seconds;
                if(end)trailing=seconds;
            }
            silentStart=-1;
        }
        var result=await tools.RunAsync(caps.RequireTool(),
            ["-v","error","-xerror","-nostdin","-threads","1","-filter_threads","1",..LocalInput.Read(path,info),
            "-map","0:a:0","-vn","-ac","2","-ar","8000","-c:a","pcm_s16le","-f","s16le","pipe:1"],ct,read:async(s,c)=>
        {
            var buffer=new byte[block*4*100];
            int got;
            while((got=await s.ReadAtLeastAsync(buffer,buffer.Length,false,c))>0)
            {
                for(int j=0;j<got;j+=block*4)
                {
                    int end=Math.Min(got,j+block*4);
                    int level=0;
                    for(int i=j;i<end-1;i+=2)
                        level=Math.Max(level,Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(i,2))));
                    float magnitude=level/32768f;
                    peak=Math.Max(peak,magnitude);
                    if(magnitude<.00316228)
                    {
                        if(silentStart<0)silentStart=count;
                    }
                    else FinishGap(false);
                    samples+=(end-j)/4;
                    int bin=Math.Min(bins.Length-1,(int)(count*(long)bins.Length/blocks));
                    bins[bin]=Math.Max(bins[bin],magnitude);
                    count++;
                }
            }
        });
        result.Require("corrupt");
        if(samples==0)throw new MediaException("corrupt");
        FinishGap(true);
        return new(bins,new(samples/(double)rate,silent,first,gaps,Math.Max(-120,20*Math.Log10(Math.Max(1e-6,peak))),leading,trailing));
    }

    public async Task PlaySoundAsync(string path, MediaInfo info,Capabilities caps,double start,
        Func<Stream,CancellationToken,Task> play,CancellationToken ct)
    {
        var result=await tools.RunAsync(caps.RequireTool(),
            ["-nostdin","-v","error","-threads","1","-filter_threads","1","-ss",Time(start),..LocalInput.Read(path,info),
            "-map","0:a:0","-vn","-ac","2","-ar","48000","-c:a","pcm_s16le","-f","s16le","pipe:1"],ct,read:play);
        result.Require("preview");
    }

    // Preview frames are paced by the monotonic clock. The encoded result keeps its requested rate.
    public async Task PlayVideoAsync(string path, MediaInfo info,Capabilities caps,double start,
        Func<Frame,double,Task> present,CancellationToken ct)
    {
        var (w,h)=NativeImages.Fit(info.Width,info.Height,800);
        var result=await tools.RunAsync(caps.RequireTool(),
            ["-nostdin","-v","error","-threads","2","-filter_threads","1","-ss",Time(start),..LocalInput.Read(path,info),
            "-map","0:V:0","-an","-vf",$"fps=20,scale={w}:{h}:flags=bilinear","-pix_fmt","bgra","-threads","1","-f","rawvideo","pipe:1"],ct,
            read:async (stream,token) =>
            {
                var frame=new Frame(new byte[w*h*4],w,h);
                var clock=new Stopwatch();
                long n=0;
                while(await stream.ReadAtLeastAsync(frame.Bgra,frame.Bgra.Length,false,token)==frame.Bgra.Length)
                {
                    if(!clock.IsRunning)clock.Start();
                    double t=n++/20d,delay=t-clock.Elapsed.TotalSeconds;
                    if(delay>0)await Task.Delay(TimeSpan.FromSeconds(delay),token);
                    if(delay>-.15)await present(frame,t+start);
                }
                if(n==0)throw new MediaException("preview");
            });
        result.Require("preview");
    }
}
