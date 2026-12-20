using Atlas.Core;

namespace Atlas.Optimizer;

public static class MediaRules
{
    public static bool Native(MediaInput source, Recipe options) => NativeImages.CanConvert(source.Info,options);

    public static bool CarriesAlpha(Recipe r) => r.Family switch
    {
        Family.Image=>r.Format is "png" or "webp" or "tiff" or "tga" or "gif",
        Family.Video=>r.Codec is "VP9" or "QTRLE" or "FFV1",
        _=>false
    };

    public static IEnumerable<Alert> Warnings(MediaInput media,Recipe options, OutputMode mode)
    {
        var m=media.Info;
        if(media.Unity.Protected)yield return Alert.Protected;
        if(m.Family==Family.Image && media.Texture!=TextureUse.Color)yield return Alert.Special;
        if(m.Hdr)yield return Alert.Hdr;
        if(media.Unity.Root!=null && mode!=OutputMode.Replace)yield return Alert.References;
        if(m.Alpha && (options.FlattenAlpha||!CarriesAlpha(options) || options.Format=="gif" && m.Format!="gif"))
            yield return Alert.Alpha;
        if(m.Profile && (!options.KeepProfile||!Native(media,options)))yield return Alert.Profile;
        if(m.Metadata || options.Strip)yield return Alert.Metadata;
        if(m.Rotated)yield return Alert.Orientation;
        if(options.MaxEdge>0 && Math.Max(m.Width,m.Height)>options.MaxEdge)yield return Alert.Reduce;
        if(m.OtherTracks>0 || m.VisualTracks>1)yield return Alert.Layers;
        if(m.AudioTracks>1)yield return Alert.ExtraAudio;
        if(m.Family==Family.Audio || m.AudioTracks>0)
        {
            if(options.Channels!=ChannelMode.Original)yield return Alert.Channels;
            int rate=Rate(m,options);
            if(rate>0 && rate!=m.SampleRate)yield return Alert.SampleRate;
            if(options.Normalize||options.Channels!=ChannelMode.Original||rate!=m.SampleRate||
                m.Family==Family.Video && options.Sound!=VideoAudio.Copy ||
                m.Family==Family.Audio && options.Format is not ("wav" or "flac"))yield return Alert.Timing;
            if(options.Normalize)yield return Alert.Clip;
            if(m.Family==Family.Video && options.Sound==VideoAudio.Remove)yield return Alert.Cover;
        }
        if(m.Family==Family.Video && options.Fps>0)yield return Alert.FrameRate;
        if(m.Family==Family.Video && options.Codec is not ("QTRLE" or "FFV1") ||
            m.Family==Family.Image && options.Format is "jpg" or "avif" or "gif" ||
            m.Family==Family.Image && options.Format=="webp" && !options.Lossless ||
            m.Family==Family.Audio && options.Format is not ("flac" or "wav"))
            yield return Alert.Lossy;
        if(m.Format!=options.Format)yield return Alert.Transcode;
    }

    public static string AudioFormat(Recipe recipe) => recipe.Family==Family.Audio ? recipe.Format :
        recipe.Sound switch
        {
            VideoAudio.Auto => recipe.Format switch { "webm"=>"opus","avi"=>"mp3",_=>"aac" },
            VideoAudio.AAC=>"aac", VideoAudio.MP3=>"mp3", VideoAudio.Opus=>"opus",
            VideoAudio.Copy=>"copy", _=>"remove"
        };
    public static int Rate(MediaInfo m, Recipe recipe) => AudioFormat(recipe)=="opus" ? 48000 :
        recipe.SampleRate>0?recipe.SampleRate:m.SampleRate;

    public static void Validate(MediaInput source, Recipe recipe, OutputMode mode, Capabilities caps,MediaSettings limits)
    {
        recipe.Validate();
        var m=source.Info;
        if(!Enum.IsDefined(mode) || !Enum.IsDefined(m.Family) || recipe.Family!=m.Family)throw new MediaException("format");
        if(!caps.Supports(recipe.Format))throw new MediaException("unavailable");
        if(!Native(source,recipe) && caps.Tools==null)throw new MediaException("engine");
        if(source.Size<=0||m.PixelsCount>limits.MaxPixelsMi*Units.MiB)throw new MediaException("limit");
        if(mode!=OutputMode.External && source.Unity.Protected)throw new MediaException("protected");
        if(mode==OutputMode.Replace)
        {
            if(Formats.Suffix(source.Path)!=recipe.Format || m.Format!=recipe.Format)throw new MediaException("replace-type");
            if(source.Unity.Root!=null && source.Unity.Guid==null)throw new MediaException("sidecar");
        }
        if(m.Hdr || m.Family==Family.Image && m.Depth>8 || m.Family==Family.Video && m.Depth>8 && recipe.Codec!="FFV1")
            throw new MediaException("precision");
        if(m.Alpha && !recipe.FlattenAlpha && (!CarriesAlpha(recipe) || recipe.Format=="gif" && m.Format!="gif"))
            throw new MediaException("alpha");
        if(m.Depth>8 && m.Alpha && m.Family==Family.Video)throw new MediaException("precision");
        if(m.Frames>1 && m.Format=="gif" && m.Timeline==null)throw new MediaException("animated");
        if(m.Profile && recipe.KeepProfile && !Native(source,recipe)) throw new MediaException("profile");
        if(m.Family==Family.Image)
        {
            if(m.Rotated)throw new MediaException("orientation");
            if(m.Frames>1 && (m.Format!="gif"||recipe.Format!="gif"))throw new MediaException("animated");
            if(m.VisualTracks>1)throw new MediaException("layers");
            if(source.Texture is TextureUse.Normal or TextureUse.Mask or TextureUse.Linear)
            {
                if(!Native(source,recipe) || recipe.Format!="png" || recipe.MaxEdge>0 &&
                    recipe.MaxEdge<Math.Max(m.Width,m.Height) || recipe.FlattenAlpha || !recipe.KeepProfile ||
                    recipe.Strip || mode==OutputMode.Replace && m.Format!="png")
                    throw new MediaException("special");
            }
            if(mode==OutputMode.Replace && m.Format=="gif" && m.Frames>1)throw new MediaException("animated");
            if(m.Format=="tiff" && mode==OutputMode.Replace) throw new MediaException("layers");
        }
        if(m.Family==Family.Video)
        {
            if(m.VisualTracks!=1 && !recipe.DropExtras)throw new MediaException("layers");
            if(caps.Cpu(recipe.Codec)==null && (recipe.Device==DeviceChoice.Cpu || caps.Gpu(recipe.Codec)==null))
                throw new MediaException("unavailable");
            if(recipe.Device==DeviceChoice.Hardware && caps.Gpu(recipe.Codec)==null)throw new MediaException("hardware");
            if(recipe.Rate==RateControl.TargetSize && m.Duration<=0)throw new MediaException("duration");
            if(recipe.Codec is "FFV1" or "QTRLE" && recipe.Rate!=RateControl.Quality)throw new MediaException("rate");
        }
        if(m.Family!=Family.Image && (m.OtherTracks>0 || m.AudioTracks>1) && !recipe.DropExtras)
            throw new MediaException("tracks");
        if(m.Family!=Family.Image && m.AudioTracks>0)
        {
            string fmt=AudioFormat(recipe);
            if(fmt=="copy" && (recipe.SampleRate>0 || recipe.Normalize || recipe.Channels!=ChannelMode.Original))
                throw new MediaException("audio-copy");
            if(fmt is not ("remove" or "copy") && !caps.Encoders.Contains(EncodeCommand.AudioEncoder(m,fmt)))
                throw new MediaException("unavailable");
            if(recipe.Format=="webm" && fmt is not ("opus" or "remove" or "copy") ||
                recipe.Format=="avi" && fmt=="opus" || recipe.Format=="mov" && fmt=="opus")
                throw new MediaException("container");
            if(fmt=="mp3" && (recipe.AudioKbps>320 || recipe.AudioKbps<32 ||
                m.Channels>2 && recipe.Channels==ChannelMode.Original || Rate(m,recipe)>48000))
                throw new MediaException("rate");
            if(fmt=="opus" && recipe.SampleRate is not (0 or 48000))throw new MediaException("rate");
            if(fmt=="flac" && (m.Depth>24 || m.Codec.StartsWith("pcm_f",StringComparison.Ordinal)))
                throw new MediaException("precision");
        }
    }

    public static int VideoBudget(MediaInfo info,Recipe recipe)
    {
        if(recipe.Rate!=RateControl.TargetSize)return recipe.VideoKbps;
        if(info.Duration<=0)throw new MediaException("duration");
        double audio=recipe.Sound==VideoAudio.Remove || info.AudioTracks==0?0:recipe.AudioKbps;
        var raw=recipe.TargetMiB*Units.MiB*8*.975/info.Duration/1000-audio;
        if(raw<32)throw new MediaException("budget");
        return (int)Math.Clamp(Math.Round(raw),32,2000000);
    }
}
