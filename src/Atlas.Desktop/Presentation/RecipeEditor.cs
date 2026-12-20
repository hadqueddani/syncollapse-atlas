using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Atlas.Desktop;

public sealed class RecipeEditor(OptimizerModel owner,Recipe recipe):ObservableObject
{
    public Words L=>owner.L;
    public Recipe Value { get; private set; }=recipe;
    public bool Image=>Value.Family==Family.Image;
    public bool Video=>Value.Family==Family.Video;
    public bool Audio=>Value.Family==Family.Audio;
    public bool Visual=>!Audio;
    public bool SupportsLossless=>Image && Value.Format=="webp";
    public bool ShowQuality=>Image && (Value.Format=="jpg" || Value.Format=="avif" || Value.Format=="webp" && !Value.Lossless);
    public bool ShowCompression=>Value.Format is "png" or "flac";
    public bool HasSound=>Audio || Video && Value.Sound is not (VideoAudio.Remove or VideoAudio.Copy);
    public bool CanSelectRate=>HasSound && MediaRules.AudioFormat(Value)!="opus";
    public bool HasBitrate=>HasSound && Value.Format is not ("flac" or "wav");
    public bool HasVideoRate=>Video && Value.Codec is not ("QTRLE" or "FFV1");
    public bool ShowQuantizer=>HasVideoRate && Value.Rate==RateControl.Quality;
    public bool ShowKbps=>HasVideoRate && Value.Rate==RateControl.Bitrate;
    public bool ShowTarget=>HasVideoRate && Value.Rate==RateControl.TargetSize;
    public bool SupportsGpu=>Video && owner.Engine.Gpu(Value.Codec)!=null;
    public bool CanDropTracks=>!Image;
    public string ActualEncoder=>Video?((Value.Device!=DeviceChoice.Cpu?owner.Engine.Gpu(Value.Codec):null)??
        owner.Engine.Cpu(Value.Codec)??L.MediaUnavailable):"";
    public string[] OutputFormats { get; }=owner.Engine.Available(recipe.Family);
    public string[] Codecs {get;private set;}=owner.Engine.VideoOptions(recipe.Format);
    public string[] Devices=>SupportsGpu?["Auto","CPU","GPU"]:["Auto","CPU"];
    public string[] Rates=>[L.T("Quality","Calidad"),"Bitrate",L.T("Target size","Tamaño")];
    public string[] Speeds=>[L.T("Fast","Rápida"),L.T("Balanced","Equilibrada"),L.T("Slow","Lenta")];
    public string[] Sampling=>Formats.Rates.Select(x=>x==0?L.MediaDefault:$"{x:N0} Hz").ToArray();
    public string[] ChannelNames=>[L.MediaDefault,"Mono",L.T("Stereo","Estéreo")];
    public string[] SoundNames=>["Auto",L.T("Copy track","Copiar pista"),"AAC","Opus","MP3",L.T("No audio","Sin audio")];

    void Set(Recipe next)
    {
        if(Value==next || owner.Shell.Busy)return;
        var old=Value;
        Value=next;
        owner.Edit(next);
        if(old.Format!=next.Format)
        {
            Codecs=owner.Engine.VideoOptions(next.Format);
            OnPropertyChanged(nameof(Codecs));
            OnPropertyChanged(nameof(FormatIndex));
            OnPropertyChanged(nameof(CodecIndex));
            OnPropertyChanged(nameof(Lossless));
            OnPropertyChanged(nameof(SampleRate));
            OnPropertyChanged(nameof(Sound));
        }
        if(old.Codec!=next.Codec || old.Format!=next.Format)
        {
            OnPropertyChanged(nameof(CodecIndex));
            OnPropertyChanged(nameof(Devices));
            OnPropertyChanged(nameof(Device));
            OnPropertyChanged(nameof(Rate));
        }
        if(old.Sound!=next.Sound)
        {
            OnPropertyChanged(nameof(SampleRate));
            OnPropertyChanged(nameof(Normalize));
            OnPropertyChanged(nameof(Channels));
        }
        foreach(var key in new[]{nameof(SupportsLossless),nameof(ShowQuality),nameof(ShowCompression),
            nameof(HasSound),nameof(CanSelectRate),nameof(HasBitrate),nameof(HasVideoRate),nameof(ShowQuantizer),
            nameof(ShowKbps),nameof(ShowTarget),nameof(SupportsGpu),nameof(ActualEncoder)})OnPropertyChanged(key);
    }
    public int FormatIndex
    {
        get=>Array.IndexOf(OutputFormats,Value.Format);
        set {if(value>=0 && value<OutputFormats.Length)Format=OutputFormats[value];}
    }
    public int CodecIndex
    {
        get=>Array.IndexOf(Codecs,Value.Codec);
        set {if(value>=0 && value<Codecs.Length)Codec=Codecs[value];}
    }
    public string Format
    {
        get=>Value.Format;
        set
        {
            if(value==null || value==Value.Format || !OutputFormats.Contains(value))return;
            var next=Value with {Format=value,Lossless=Image && (value is "bmp" or "tga" or "tiff" or "png" ||
                value=="webp" && Value.Lossless)};
            if(Video)
            {
                var codecs=owner.Engine.VideoOptions(value);
                if(!codecs.Contains(next.Codec))next=next with {Codec=codecs.FirstOrDefault()??Formats.Codecs(value).First()};
                next=next with {Device=DeviceChoice.Auto,Sound=VideoAudio.Auto};
                if(next.Codec is "QTRLE" or "FFV1")next=next with {Rate=RateControl.Quality};
            }
            if(MediaRules.AudioFormat(next)=="opus")next=next with {SampleRate=48000};
            Set(next);
        }
    }
    public string Codec
    {
        get=>Value.Codec;
        set
        {
            if(value==null || !Codecs.Contains(value) || value==Value.Codec)return;
            Set(Value with {Codec=value,Device=DeviceChoice.Auto,
                Rate=value is "QTRLE" or "FFV1"?RateControl.Quality:Value.Rate});
        }
    }
    public int Device { get=>(int)Value.Device; set {if(value>=0 && value<Devices.Length)Set(Value with {Device=(DeviceChoice)value});} }
    public int Speed { get=>(int)Value.Speed; set {if(value is >=0 and <3)Set(Value with {Speed=(Speed)value});} }
    public int Rate { get=>(int)Value.Rate; set {if(value is >=0 and <3)Set(Value with {Rate=(RateControl)value});} }
    public int SampleRate
    {
        get=>Array.IndexOf(Formats.Rates,MediaRules.AudioFormat(Value)=="opus"?48000:Value.SampleRate);
        set {if(CanSelectRate && value>=0 && value<Formats.Rates.Length)Set(Value with {SampleRate=Formats.Rates[value]});}
    }
    public int Channels { get=>(int)Value.Channels; set {if(value is >=0 and <3)Set(Value with {Channels=(ChannelMode)value});} }
    public int Sound
    {
        get=>(int)Value.Sound;
        set
        {
            if(value is <0 or >5 || value==Sound)return;
            var next=Value with {Sound=(VideoAudio)value};
            if(MediaRules.AudioFormat(next)=="opus")next=next with {SampleRate=48000};
            if(next.Sound is VideoAudio.Copy or VideoAudio.Remove)
                next=next with {Normalize=false,Channels=ChannelMode.Original,SampleRate=0};
            Set(next);
        }
    }
    public decimal Quality {get=>Value.Quality;set=>Set(Value with {Quality=(int)value});}
    public decimal MaxEdge {get=>Value.MaxEdge;set=>Set(Value with {MaxEdge=(int)value});}
    public bool Lossless {get=>Value.Lossless;set=>Set(Value with {Lossless=value});}
    public bool Strip {get=>Value.Strip;set=>Set(Value with {Strip=value});}
    public bool KeepProfile {get=>Value.KeepProfile;set=>Set(Value with {KeepProfile=value});}
    public bool FlattenAlpha {get=>Value.FlattenAlpha;set=>Set(Value with {FlattenAlpha=value});}
    public decimal AudioKbps {get=>Value.AudioKbps;set=>Set(Value with {AudioKbps=(int)value});}
    public bool Normalize {get=>Value.Normalize;set=>Set(Value with {Normalize=value});}
    public decimal Crf {get=>Value.Crf;set=>Set(Value with {Crf=(int)value});}
    public decimal VideoKbps {get=>Value.VideoKbps;set=>Set(Value with {VideoKbps=(int)value});}
    public decimal TargetMiB {get=>Value.TargetMiB;set=>Set(Value with {TargetMiB=(int)value});}
    public decimal Fps {get=>Value.Fps;set=>Set(Value with {Fps=value});}
    public bool DropExtras {get=>Value.DropExtras;set=>Set(Value with {DropExtras=value});}
    public decimal Compression {get=>Value.Compression;set=>Set(Value with {Compression=(int)value});}
    public static string Describe(Recipe r)
    {
        string edge=r.MaxEdge>0?$"  ·  ≤ {r.MaxEdge} px":"";
        string size=r.Rate switch
        {
            RateControl.Quality=>r.Codec is "QTRLE" or "FFV1"?"":$"  ·  Q {r.Crf}",
            RateControl.Bitrate=>$"  ·  {r.VideoKbps} kb/s",_=>$"  ·  ≈ {r.TargetMiB} MiB"
        };
        return r.Format.ToUpperInvariant()+ (r.Family switch
        {
            Family.Image=>(r.Format switch
            {
                "png"=>$"  ·  zlib {r.Compression}", "tiff"=>"  ·  Deflate", "tga"=>"  ·  RLE",
                "webp" when r.Lossless=>"  ·  1:1", "webp" or "jpg" or "avif"=>$"  ·  Q {r.Quality}", _=>""
            })+edge,
            Family.Audio=>(r.Format switch { "flac"=>$"  ·  C {r.Compression}", "wav"=>"",_=>$"  ·  {r.AudioKbps} kb/s" })+
                (r.SampleRate>0?$"  ·  {r.SampleRate} Hz":"")+(r.Channels==ChannelMode.Original?"":"  ·  "+r.Channels),
            _=>"  ·  "+r.Codec+size+edge+(r.Fps>0?$"  ·  {r.Fps} fps":"")
        });
    }
}
