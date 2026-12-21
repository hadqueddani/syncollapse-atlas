using Atlas.Desktop.Controls;
using Atlas.Engineering;
using Atlas.Optimizer;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Atlas.Desktop;

public sealed partial class DiffModel:IMediaDisplay
{
    ComparedMedia? media;
    ComparedFrames? frames;
    CancellationTokenSource? seek;
    readonly SemaphoreSlim decode=new(1,1);
    [ObservableProperty] double split=50;
    [ObservableProperty] double position;
    [ObservableProperty] bool seeking;
    [ObservableProperty] Choice<LayerMode>? display;
    public Choice<LayerMode>[] Layers {get;private set;}=[];
    public bool MediaOpen=>media!=null && FileView;
    public bool Comparing=>true;
    public bool IsSound=>media?.A.Family==Family.Audio;
    public bool CanSplit=>!IsSound && Layer is LayerMode.Overlay or LayerMode.Wipe;
    public bool Playing=>false;
    public bool ShowResult=>false;
    public bool Alpha=>media?.A.Alpha==true || media?.B.Alpha==true;
    public int FrameIndex {get;private set;}
    public LayerMode Layer=>Display?.Value??LayerMode.Wipe;
    public string LabelA=>"A    "+(media?.A.Description??"");
    public string LabelB=>"B    "+(media?.B.Description??"");
    public string WipeLabel=>Layer==LayerMode.Overlay?T("Opacity B","Opacidad B"):T("Divider","Divisor");
    public bool HasClock=>media?.SeekEnd>0;
    double Time=>(media?.SeekEnd??0)*Position*.01;
    public string Clock=>Time.ToString("N3",E.Culture)+" s";
    public string FrameNote
    {
        get
        {
            if(media==null)return "";
            if(IsSound)return T("A above · B below  ·  Shared time scale","A arriba · B abajo  ·  Escala temporal común");
            if(frames==null)return "";
            if(frames.Pixels==null)return T("Different resolutions. Pixel counts are unavailable.","Resoluciones diferentes. El recuento de píxeles no está disponible.");
            string label=frames.Resized?T("Scaled preview","Vista reducida"):T("Decoded BGRA","BGRA decodificado");
            var diff=frames.Pixels;
            return $"{label}   ·   {frames.A.Width} × {frames.A.Height}   ·   {diff.Changed:N0} / {diff.Count:N0} "+
                T("changed pixels","píxeles distintos")+$"   ·   μΔ {diff.MeanDelta:0.00} / 255";
        }
    }
    public WriteableBitmap? BeforeImage {get;private set;}
    public WriteableBitmap? AfterImage {get;private set;}
    public WriteableBitmap? DifferenceImage {get;private set;}
    public float[]? BeforeWave=>media?.WaveA?.Peaks;
    public float[]? AfterWave=>media?.WaveB?.Peaks;
    double Duration=>Math.Max(media?.WaveA?.Statistics.Seconds??0,media?.WaveB?.Statistics.Seconds??0);
    public double WidthA=>Duration>0?(media?.WaveA?.Statistics.Seconds??0)/Duration:1;
    public double WidthB=>Duration>0?(media?.WaveB?.Statistics.Seconds??0)/Duration:1;

    partial void OnDisplayChanged(Choice<LayerMode>? value)
    {
        OnPropertyChanged(nameof(Layer));OnPropertyChanged(nameof(CanSplit));OnPropertyChanged(nameof(WipeLabel));
    }
    partial void OnPositionChanged(double value)
    {
        OnPropertyChanged(nameof(Clock));
        if(!IsSound && media is {} pair && HasClock)_=Seek(pair,Time);
    }

    Task Seek(ComparedMedia pair,double time)=>Safe(async()=>
    {
        Stop(ref seek);
        var local=seek=CancellationTokenSource.CreateLinkedTokenSource(VisibleToken);
        var ct=local.Token;
        Seeking=true;
        try
        {
            await Task.Delay(160,ct);
            await decode.WaitAsync(ct);
            try
            {
                var value=await pair.SeekAsync(time,ct);
                ct.ThrowIfCancellationRequested();
                if(pair==media)Present(value);
            }
            finally{decode.Release();}
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        finally{if(local==seek){Seeking=false;Stop(ref seek);}}
    });
    void Present(ComparedFrames value)
    {
        WriteableBitmap? Assign(WriteableBitmap? old,Frame? src)
        {
            var output=src==null?null:FrameSurface.Update(src,old);
            if(old!=output)old?.Dispose();
            return output;
        }
        frames=value;
        BeforeImage=Assign(BeforeImage,value.A);
        AfterImage=Assign(AfterImage,value.B);
        DifferenceImage=Assign(DifferenceImage,value.Pixels?.Image);
        FrameIndex++;OnPropertyChanged(nameof(FrameIndex));OnPropertyChanged(nameof(FrameNote));
    }
    void MediaChoices()
    {
        Layers=[
            new(LayerMode.Wipe,T("Wipe","Deslizar")),
            new(LayerMode.Overlay,T("Overlay","Superponer")),
            ..frames?.Pixels!=null?new[]{new Choice<LayerMode>(LayerMode.Difference,T("Pixel difference","Diferencia por píxel"))}:[],
            new(LayerMode.First,T("Only A","Solo A")),new(LayerMode.Second,T("Only B","Solo B"))];
        Display=Layers[0];
    }
    void ClearMedia()
    {
        Stop(ref seek);
        media?.Dispose();media=null;frames=null;
        var x=BeforeImage;var y=AfterImage;var diff=DifferenceImage;
        BeforeImage=AfterImage=DifferenceImage=null;
        x?.Dispose();y?.Dispose();diff?.Dispose();
        Seeking=false;Position=0;Split=50;
    }
    void AddMediaFields(List<DetailField> fields,List<string> notes)
    {
        if(media==null)return;
        string icc=T("ICC profile detected","Perfil ICC detectado");
        void Side(string label,MediaInfo m,Waveform? wave)
        {
            fields.Insert(0,new(label,m.Description));
            if(m.Width>0)
            {
                fields.Add(new(label+"   ·   "+T("Color space","Espacio de color"),m.ColorSpace??"—"));
                fields.Add(new(label+"   ·   "+icc,E.Yes(m.Profile)));
                fields.Add(new(label+"   ·   HDR",E.Yes(m.Hdr)));
                fields.Add(new(label+"   ·   "+T("Pixels","Píxeles"),m.Pixels??"—"));
            }
            if(wave!=null)fields.Add(new(label+"   ·   "+T("Peak","Pico"),wave.Statistics.PeakDb.ToString("N2",E.Culture)+" dBFS"));
        }
        Side("B",media.B,media.WaveB);Side("A",media.A,media.WaveA);
        notes.Add(IsSound?T("Peak envelope sampled at 8 kHz in stereo.","Envolvente de picos a 8 kHz en estéreo."):
            T("This comparison uses 8-bit decoded pixels. Profiles, alpha, scaling and HDR conversion can affect the result.",
            "Se usan píxeles decodificados a 8 bits. El perfil, alfa, escalado y conversión HDR pueden influir."));
    }
}
