using System.Buffers.Binary;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Engineering;

public enum SimilarityKind { Sha256,Pixels,Resampled,Sound,Shape }
public sealed record Fingerprint(SimilarityKind Kind,int Width,int Height,double Duration,byte[] Samples,string Detail,MeshFile[]? Buffers=null);
public sealed record SimilarityHit(string A,string B,string GuidA,string GuidB,SimilarityKind Kind,double Score,
    string DetailA,string DetailB,string Hash="")
{
    public bool DifferentGuids=>GuidA!="" && GuidB!="" && GuidA!=GuidB;
    public bool Exact=>Kind==SimilarityKind.Sha256;
}
public sealed record SkippedMatch(string Path,string Reason);
public sealed record SimilarityResult(SimilarityHit[] Pairs,SkippedMatch[] Skipped,int Analyzed,int Reused,bool Limited);

internal static class MediaFingerprint
{
    // Downsample an unassociated BGRA preview into premultiplied colour and alpha.
    public static Fingerprint Image(Frame preview,MediaInfo info)
    {
        const int edge=12;
        int w=preview.Width,h=preview.Height;
        byte[] sample=new byte[edge*edge*4];
        for(int y=0;y<edge;y++)
        for(int x=0;x<edge;x++)
        {
            int startX=x*w/edge,endX=Math.Max(startX+1,(x+1)*w/edge);
            int startY=y*h/edge,endY=Math.Max(startY+1,(y+1)*h/edge);
            long b=0,g=0,r=0,a=0;
            for(int iy=startY;iy<endY;iy++)
            for(int ix=startX;ix<endX;ix++)
            {
                int offset=(iy*w+ix)*4;
                int alpha=preview.Bgra[offset+3];
                b+=preview.Bgra[offset]*alpha;
                g+=preview.Bgra[offset+1]*alpha;
                r+=preview.Bgra[offset+2]*alpha;
                a+=alpha;
            }
            int size=(endY-startY)*(endX-startX),i=(y*edge+x)*4;
            sample[i]=(byte)(b/(255*size));sample[i+1]=(byte)(g/(255*size));
            sample[i+2]=(byte)(r/(255*size));sample[i+3]=(byte)(a/size);
        }
        return new(SimilarityKind.Pixels,info.Width,info.Height,0,sample,info.Geometry);
    }

    public static async Task<Fingerprint> Audio(string file,MediaInfo info,Capabilities caps,ToolProcess tools,CancellationToken ct)
    {
        const int cutoff=90,rate=8000;
        byte[] pcm=new byte[cutoff*rate*2+2];
        int bytes=0;
        var result=await tools.RunAsync(caps.RequireTool(),
            ["-v","error","-xerror","-nostdin","-threads","1","-filter_threads","1",..LocalInput.Read(file,info),
             "-map","0:a:0","-vn","-t","90","-ar","8000","-ac","1","-c:a","pcm_s16le","-f","s16le","pipe:1"],
            ct,TimeSpan.FromSeconds(45),read:async (stream,token)=>
            {
                bytes=await stream.ReadAtLeastAsync(pcm,pcm.Length,false,token);
                if(bytes>=pcm.Length)throw new MediaException("limit");
            });
        result.Require("preview");
        if(bytes<128 || bytes%2!=0 || info.Duration<=0)throw new MediaException("corrupt");
        return Spectrum(pcm,bytes/2,info,ct);
    }

    // 32 temporal bins, 16 spectral bands, sinusoidal windows. Match timbre and energy after gain
    // normalization. This is explicitly a similarity cue, not an identity test or full-track digest.
    static Fingerprint Spectrum(byte[] pcm,int samples,MediaInfo info,CancellationToken ct)
    {
        const int size=256,frames=32,bands=16;
        int[] bins=[0,2,3,4,5,7,9,12,15,20,26,34,44,57,75,98,128];
        Span<double> window=stackalloc double[size],real=stackalloc double[size],imag=stackalloc double[size];
        for(int i=0;i<size;i++)window[i]=.5-.5*Math.Cos(Math.Tau*i/(size-1));
        double[] values=new double[frames*bands];
        for(int pos=0;pos<samples;pos+=size/2)
        {
            ct.ThrowIfCancellationRequested();
            real.Clear();imag.Clear();
            for(int i=0;i<size && pos+i<samples;i++)
                real[i]=BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan((pos+i)*2,2))*window[i];
            for(int i=1,j=0;i<size;i++)
            {
                int bit=size/2;
                for(; (j&bit)!=0; bit>>=1)j^=bit;
                j^=bit;
                if(i<j)(real[i],real[j])=(real[j],real[i]);
            }
            for(int length=2;length<=size;length*=2)
            {
                double wr=Math.Cos(-Math.Tau/length),wi=Math.Sin(-Math.Tau/length);
                for(int i=0;i<size;i+=length)
                {
                    double re=1,im=0;
                    for(int j=i;j<i+length/2;j++)
                    {
                        int k=j+length/2;
                        double r=real[k]*re-imag[k]*im, b=real[k]*im+imag[k]*re;
                        real[k]=real[j]-r;imag[k]=imag[j]-b;real[j]+=r;imag[j]+=b;
                        (re,im)=(re*wr-im*wi,re*wi+im*wr);
                    }
                }
            }
            int bin=pos*frames/samples;
            for(int band=0;band<bands;band++)
                for(int j=bins[band];j<bins[band+1];j++)
                    values[bin*bands+band]+=real[j]*real[j]+imag[j]*imag[j];
        }
        double max=values.Max();
        if(max<1)throw new MediaException("silence");
        var packed=values.Select(x=>(byte)Math.Round(255*Math.Log(1+1000*x/max)/Math.Log(1001))).ToArray();
        return new(SimilarityKind.Sound,0,0,info.Duration,packed,info.Clock+" · "+info.SampleRate+" Hz");
    }

    public static double Compare(Fingerprint a,Fingerprint b)
    {
        if(a.Kind!=b.Kind || a.Samples.Length!=b.Samples.Length || a.Samples.Length==0)return 0;
        if(a.Kind==SimilarityKind.Pixels && Math.Abs(a.Width*(double)b.Height/(b.Width*a.Height)-1)>.032)return 0;
        if(a.Kind==SimilarityKind.Sound && Math.Abs(a.Duration-b.Duration)>Math.Max(.13,Math.Min(a.Duration,b.Duration)*.005))return 0;
        if(a.Kind==SimilarityKind.Shape && (a.Width!=b.Width || a.Height!=b.Height))return 0;
        long delta=0,aa=0,bb=0,dot=0;
        for(int i=0;i<a.Samples.Length;i++)
        {
            int x=a.Samples[i],y=b.Samples[i],d=x-y;
            delta+=d*d;aa+=x*x;bb+=y*y;dot+=x*y;
        }
        var rms=Math.Sqrt(delta/(double)a.Samples.Length)/255;
        if(a.Kind==SimilarityKind.Sound)return aa>0 && bb>0?Math.Clamp(.8*dot/Math.Sqrt((double)aa*bb)+.2*(1-rms),0,1):0;
        return Math.Max(0,1-rms);
    }
}
