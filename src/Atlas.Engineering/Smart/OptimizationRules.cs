using System.Globalization;
using Atlas.Core;

namespace Atlas.Engineering;

public sealed class OptimizationRules
{
    readonly OptimizationProfile profile;
    readonly PlatformProfile device;
    readonly Dictionary<string,Advice> advice=new(StringComparer.Ordinal);
    readonly HashSet<string> excluded;
    readonly HashSet<string> ignored;

    public OptimizationRules(OptimizationProfile profile,PlatformProfile device,IEnumerable<string>? exclude=null,
        IEnumerable<string>? ignore=null)
    {
        this.profile=profile.Validate();
        device.Validate();
        this.device=device;
        excluded=new(exclude??[],RelativePath.Comparer);
        ignored=new(ignore??[],StringComparer.Ordinal);
    }

    public Advice[] Results() => Ranking.Sort(advice.Values,OrderMetric.Priority).ToArray();

    public void Add(Rule rule,string category,string[] files,string evidence,string current="",
        Suggestion? proposal=null,Execution execution=Execution.Manual,EvidenceQuality confidence=EvidenceQuality.High,
        Risk risk=Risk.Moderate,Impact quality=Impact.None,Effort cost=Effort.Low,Savings? savings=null,string[]? dependencies=null,
        string key="",string objectKey="",string? context=null,FrameSignal? frame=null,GeometrySignal? geometry=null)
    {
        if (!profile.Includes(rule) || !Advice.IsOutput(rule,current) && files.Any(excluded.Contains)) return;
        string id=Advice.Key(rule,key.Length>0?key:files.FirstOrDefault()??evidence,device.Target.ToString());
        if (ignored.Contains(id)) return;
        if (profile.PreserveQuality && quality!=Impact.None && execution==Execution.EditorReview)
            execution=Execution.Manual;
        var item=new Advice(id,rule,category,files,device.Name,evidence,current,proposal??new(ChangeAction.None),execution,
            confidence,risk,quality,cost,savings??new(),dependencies??[],0,ObjectKey:objectKey,Context:context,Frame:frame,Geometry:geometry);
        advice.TryAdd(id,item with {Priority=Ranking.Score(item,profile.Ranking)});
    }

    public void Inspect(MemoryEstimate m)
    {
        var r=m.Resource;
        string path=r.Path;
        string id=(r.Guid.Length>0?r.Guid:r.Path)+"#"+r.ObjectId;
        bool editor=r.Origin==DataOrigin.Editor && !r.Synthetic && r.Guid.Length==32 && r.MetaHash.Length==64 &&
            r.SourceHash.Length==64 && device.Matches(r.Platform) && AssetRules.IsAsset(path);
        string config=string.Join(" · ",new[]{r.Importer,r.Override,r.Use,r.Bundle}.Where(s=>s.Length>0));

        void Suggest(Rule code,string value,ChangeAction action,string set,Simulation? test=null,
            bool supported=false,Risk risk=Risk.Moderate,Impact impact=Impact.Potential,Effort cost=Effort.Moderate)
        {
            Scenario? delta=test==null?null:MemoryEstimator.Simulate(m,device,test);
            Add(code,r.Type.ToString(),[path],value,config,new(action,set,device.ImportTarget),
                editor && supported ? Execution.EditorReview : Execution.Manual,m.Confidence,risk,impact,cost,
                new(Cpu:delta?.CpuSaving,Gpu:delta?.GpuSaving),key:id,objectKey:r.Key);
        }

        if (r.Texture is {} t)
        {
            var size=TextureCalculator.Compute(t);
            int maximum=Math.Max(size?.Width??t.Width,size?.Height??t.Height);
            string data=$"{t.Width} × {t.Height} · {t.Format}";
            bool regular=r.Importer=="TextureImporter" && !t.Cube && t.Depth==1 && t.Layers==1 && r.Use is "Default" or "Sprite";
            if (maximum>profile.TextureLimit && (t.Maximum==0 || t.Maximum>profile.TextureLimit))
                Suggest(Rule.TextureSize,data,ChangeAction.TextureLimit,profile.TextureLimit.ToString(CultureInfo.InvariantCulture),
                    new(Maximum:profile.TextureLimit),regular,impact:Impact.Likely);
            var candidate=t with {Format=profile.TextureFormat};
            if (size is {Block.Compressed:false,Full:>=262144} && TextureCalculator.Format(profile.TextureFormat) is {Compressed:true} &&
                TextureCalculator.Compute(candidate)?.Full<size.Full)
            {
                var support=device.Compatibility(candidate);
                bool channels=!(r.SourceAlpha==true && TextureCalculator.Format(profile.TextureFormat)?.Channels<4);
                bool compatible=regular && channels && t.Format is "RGB24" or "RGBA32" or "ARGB32" or "BGRA32" &&
                    support==FormatSupport.Typical && profile.TextureFormat is "BC1" or "BC3" or "BC7" or
                        "ETC2_RGB" or "ETC2_RGBA8" or "ASTC_4x4" or "ASTC_5x5" or "ASTC_6x6" or "ASTC_8x8";
                Suggest(Rule.TextureEncoding,data,ChangeAction.TextureEncoding,profile.TextureFormat,
                    new(Format:profile.TextureFormat),compatible,risk:support==FormatSupport.Typical?Risk.Moderate:Risk.High);
            }
            if (t.Readable) Suggest(Rule.TextureReadable,data+" · isReadable",ChangeAction.None,"isReadable = false",
                new(Readable:false),risk:Risk.High,impact:Impact.None);
            if (t.Mipmaps && r.Use is "Sprite" or "GUI" && !t.Streaming)
                Suggest(Rule.SpriteMipmaps,data+ " · mipmapEnabled",ChangeAction.DisableMips,"false",new(Mipmaps:false),regular);
            string stem=Path.GetFileNameWithoutExtension(path);
            if ((stem.EndsWith("_normal",StringComparison.OrdinalIgnoreCase) || stem.EndsWith("_nrm",StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(" normal",StringComparison.OrdinalIgnoreCase)) && r.Use=="Default")
                Add(Rule.NormalMap,"Texture",[path],stem,config,new(ChangeAction.None,"NormalMap"),confidence:EvidenceQuality.Low,
                    risk:Risk.High,quality:Impact.Likely,key:id,objectKey:r.Key);
            if ((r.SourceAlpha==false || r.AlphaUsed==false) && size?.Block.Channels==4 && r.Use=="Default")
                Add(Rule.AlphaChannel,"Texture",[path],data,config,confidence:EvidenceQuality.Medium,risk:Risk.High,
                    quality:Impact.Potential,key:id,objectKey:r.Key);
        }
        if (r.Audio is {} audio)
        {
            bool critical=audio.Music || audio.TimingCritical || ImporterHints.IsMusic(path) || profile.ProtectTiming;
            string data=$"{audio.Seconds:0.##} s · {audio.Channels} ch · {audio.Frequency} Hz · {audio.Codec} · {audio.Load}";
            if (m.Cpu>=profile.AudioMiB*Units.MiB || r.SourceBytes>=profile.AudioMiB*Units.MiB)
                Add(Rule.AudioSize,"Audio",[path],data,config,confidence:m.Confidence,risk:Risk.High,quality:Impact.Potential,
                    key:id,objectKey:r.Key);
            if (audio.Load==LoadPolicy.DecompressOnLoad && audio.Seconds>=profile.MusicSeconds)
                Suggest(Rule.LongAudio,data,critical?ChangeAction.None:ChangeAction.AudioLoad,critical?"":"CompressedInMemory",
                    supported:!critical && r.Importer=="AudioImporter",risk:Risk.High,impact:Impact.Potential);
            if (audio.Load==LoadPolicy.Streaming && audio.Seconds<=2)
                Add(Rule.ShortStream,"Audio",[path],data,config,confidence:EvidenceQuality.Medium,risk:Risk.Moderate,
                    quality:Impact.Potential,key:id,objectKey:r.Key);
            if (audio.Frequency>profile.SampleRate)
                Suggest(Rule.HighSampleRate,data,critical?ChangeAction.None:ChangeAction.AudioFrequency,
                    critical?"":profile.SampleRate.ToString(CultureInfo.InvariantCulture),critical?null:new(Frequency:profile.SampleRate),
                    !critical && r.Importer=="AudioImporter",Risk.High,Impact.Likely);
        }
        if (r.Video is {} v)
        {
            string evidence=$"{v.Width} × {v.Height} · {v.BitRate/1e6:0.##} Mb/s";
            if (v.BitRate>profile.VideoMbps*1_000_000L)
                Add(Rule.VideoRate,"Video",[path],evidence,config,new(ChangeAction.None,profile.VideoMbps+" Mb/s"),
                    quality:Impact.Potential,cost:Effort.High,key:id,objectKey:r.Key);
            if (Math.Max(v.Width,v.Height)>Math.Max(profile.VideoWidth,profile.VideoHeight) ||
                Math.Min(v.Width,v.Height)>Math.Min(profile.VideoWidth,profile.VideoHeight))
                Add(Rule.VideoSize,"Video",[path],evidence,config,new(ChangeAction.None,$"{profile.VideoWidth} × {profile.VideoHeight}"),
                    quality:Impact.Likely,cost:Effort.High,key:id,objectKey:r.Key);
        }
        if (r.Mesh is {} mesh)
        {
            string data=$"{mesh.Vertices:N0} v · {mesh.Indices:N0} i · {mesh.IndexBits} bit · {mesh.Compression}";
            if (mesh.Vertices>profile.Vertices)
                Suggest(Rule.MeshDensity,data,ChangeAction.MeshCompression,"Medium",
                    supported:mesh.Compression is "Off" or "Low" && r.Importer=="ModelImporter",risk:Risk.High,impact:Impact.Potential);
            if (mesh.Readable) Suggest(Rule.MeshReadable,data+" · isReadable",ChangeAction.None,"isReadable = false",
                new(Readable:false),risk:Risk.High,impact:Impact.None);
        }
    }

    public void InspectBuild(BuildView current,BuildView? previous,BuildBudget budget,CancellationToken ct)
    {
        // Only local, explicitly hashed physical output records establish this upper bound.
        // Packed, remote and source sizes are deliberately absent from the calculation.
        if(current.LocalFolder && profile.Includes(Rule.DuplicateOutput))
        {
            var groups=current.Files.Where(x=>x.Bytes>0 && x.Fingerprint.Length==64 && x.Fingerprint.All(char.IsAsciiHexDigit))
                .GroupBy(x=>(x.Bytes,x.Fingerprint));
            foreach(var group in groups)
            {
                ct.ThrowIfCancellationRequested();
                if(group.Count()<2)continue;
                var files=group.Select(x=>x.Path).Order(StringComparer.Ordinal).ToArray();
                Add(Rule.DuplicateOutput,"Build",files,"SHA-256 "+group.Key.Fingerprint,
                    $"{files.Length} × {Units.Size(group.Key.Bytes)}",execution:Execution.Manual,confidence:EvidenceQuality.Confirmed,
                    risk:Risk.High,cost:Effort.High,savings:new(Build:checked((files.Length-1)*group.Key.Bytes)),key:group.Key.Fingerprint);
            }
        }
        var layout=current.Layout;
        foreach (var pair in layout.SharedMembers)
            Add(Rule.RepeatedDependency,"AssetBundle",[pair.Key],string.Join(" · ",pair.Value.Take(8)),dependencies:pair.Value,
                confidence:EvidenceQuality.Medium,risk:Risk.High);
        foreach (var same in layout.Redundant)
            Add(Rule.IdenticalBundles,"AssetBundle",same,"SHA-256 / Hash128",confidence:EvidenceQuality.High,risk:Risk.High);
        foreach (var same in layout.SameContents)
            if(!layout.Redundant.Any(x=>x.SequenceEqual(same)))
                Add(Rule.RepeatedDependency,"AssetBundle",same,string.Join(" · ",same.Take(5)),confidence:EvidenceQuality.Low,
                    risk:Risk.High,key:"members/"+same[0]);
        foreach (var target in layout.External)
            Add(Rule.ExternalDependency,"AssetBundle",[target],target,execution:Execution.Information,confidence:EvidenceQuality.Medium,risk:Risk.Unknown);
        foreach (var item in current.Packed.Where(x=>x.Variants>profile.Variants))
            Add(Rule.ShaderVariants,"Shader",[item.Path],$"{item.Variants:N0} > {profile.Variants:N0}",risk:Risk.High,quality:Impact.Likely);
        foreach (var limit in current.Overruns(budget,previous))
            Add(Rule.BuildLimit,"Build",limit.Path.Length>0?[limit.Path]:[],$"{limit.Value:0.##} > {limit.Limit:0.##}",
                limit.Category?.ToString()??"",execution:Execution.Information,confidence:EvidenceQuality.Confirmed,risk:Risk.Low,
                key:limit.Code+limit.Path+limit.Category,context:limit.Code);
        if (previous==null) return;
        var delta=BuildComparison.Compare(previous,current,current.Preferred,ct);
        bool compatible=delta.Warnings.Length==0 && delta.Settings.Length==0;
        foreach (var c in delta.Changes.Where(x=>x.Delta>0 && x.Delta>=profile.RegressionKiB*1024L))
        {
            ct.ThrowIfCancellationRequested();
            Add(Rule.BuildRegression,"Build",[c.Path],"+"+Units.Size(c.Delta),current.Preferred.ToString(),
                confidence:compatible?EvidenceQuality.High:EvidenceQuality.Low,risk:Risk.Unknown,
                context:compatible?"buildComparison":"coverageMismatch");
        }
    }
}
