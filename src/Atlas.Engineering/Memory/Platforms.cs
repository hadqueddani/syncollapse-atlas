namespace Atlas.Engineering;

public enum DeviceFamily { Windows, Linux, MacOS, Android, IOS, Web }
public enum FormatSupport { Unknown, Typical, CheckDevice, UnsupportedByProfile }
public sealed record PlatformProfile(string Name, DeviceFamily Target, long? CpuBudget=null, long? GpuBudget=null,
    bool Unified=false, string[]? SupportedFormats=null, int MaxTexture=0)
{
    public static PlatformProfile[] Defaults => [
        new("Windows",DeviceFamily.Windows),new("Linux",DeviceFamily.Linux),new("macOS",DeviceFamily.MacOS),
        new("Android",DeviceFamily.Android,Unified:true),new("iOS",DeviceFamily.IOS,Unified:true),
        new("Web",DeviceFamily.Web)
    ];

    public string ImportTarget => Target switch
    {
        DeviceFamily.IOS => "iPhone", DeviceFamily.Android => "Android", DeviceFamily.Web => "WebGL", _=>"Standalone"
    };

    public void Validate()
    {
        Guard.Text(Name,80,true);
        Guard.Bytes(CpuBudget,GpuBudget);
        Guard.Require(Enum.IsDefined(Target) && MaxTexture is >=0 and <=131072 && (SupportedFormats?.Length??0)<=256,"profile");
        if (SupportedFormats!=null) foreach (var format in SupportedFormats) Guard.Text(format,96,true);
    }

    public bool Matches(string platform) => Target switch
    {
        DeviceFamily.Windows => platform is "Windows" or "StandaloneWindows64" or "StandaloneWindows" or "WindowsPlayer" or "WindowsEditor",
        DeviceFamily.Android => platform=="Android", DeviceFamily.IOS => platform is "iOS" or "iPhonePlayer",
        DeviceFamily.Web => platform is "Web" or "WebGL" or "WebGLPlayer",
        DeviceFamily.MacOS => platform is "macOS" or "OSXPlayer" or "StandaloneOSX" or "OSXEditor",
        _ => platform is "Linux" or "StandaloneLinux64" or "LinuxPlayer" or "LinuxEditor"
    };

    public FormatSupport Compatibility(TextureSpec texture)
    {
        if (TextureCalculator.Format(texture.Format) is not PixelBlock block) return FormatSupport.Unknown;
        if (MaxTexture>0 && Math.Min(texture.Maximum>0 ? texture.Maximum : int.MaxValue,Math.Max(texture.Width,texture.Height))>MaxTexture)
            return FormatSupport.UnsupportedByProfile;
        if (SupportedFormats is { Length: >0 })
            return SupportedFormats.Contains(texture.Format,StringComparer.OrdinalIgnoreCase)?FormatSupport.Typical:FormatSupport.UnsupportedByProfile;
        if (!block.Compressed && texture.Format is "RGBA32" or "R8" or "R8G8B8A8_UNorm" or "R8G8B8A8_SRGB") return FormatSupport.Typical;
        if (Target is DeviceFamily.Windows or DeviceFamily.Linux &&
            texture.Format is "BC1" or "BC3" or "DXT1" or "DXT5") return FormatSupport.Typical;
        return FormatSupport.CheckDevice;
    }
}
