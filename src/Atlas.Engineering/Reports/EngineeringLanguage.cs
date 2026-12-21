using System.Globalization;
using Atlas.Core;

namespace Atlas.Engineering;

/// <summary>Shared technical vocabulary for the desktop Words catalog and local reports.</summary>
public sealed partial class EngineeringLanguage(bool spanish)
{
    public bool Spanish { get; }=spanish;
    public string GitLabel(GitEvidence git)=>git.State switch
    {
        "none"=>T("No Git repository","Sin repositorio Git"),
        "clean"=>T("Git clean","Git limpio"),
        "dirty"=>T("Git changes","Cambios Git")+"   ·   "+git.Count,
        "conflict"=>T("Git conflicts","Conflictos Git"),
        _=>T("Connect Git before applying","Conecta Git antes de aplicar")
    };
    public CultureInfo Culture => CultureInfo.GetCultureInfo(Spanish?"es-PE":"en-US");
    public string T(string en,string es)=>Spanish?es:en;
    public string Time(long ticks)=>ticks>0 && ticks<=DateTime.MaxValue.Ticks ?
        new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("dd MMM yyyy  HH:mm:ss",Culture):"—";
    public string Yes(bool? value)=>value.HasValue?value==true?T("Yes","Sí"):"No":"—";
    public string Size(long? value)=>value.HasValue?(value<0?"−":"")+Units.Size(Math.Abs(value.Value)):"—";
    public string Delta(long? value)=>(value>0?"+":"")+Size(value);
    public string Percent(double? value)=>value?.ToString("0.##",Culture)+(value.HasValue?"%":"—");
    public string Duration(long? ms)=>ms.HasValue?(ms.Value/1000d).ToString("0.###",Culture)+" s":"—";
    public string Name(Enum value)=>value switch
    {
        BuildCategory.Texture => T("Textures", "Texturas"),
        BuildCategory.Audio => T("Audio", "Audio"),
        BuildCategory.Video => T("Video", "Vídeo"),
        BuildCategory.Model => T("3D models", "Modelos 3D"),
        BuildCategory.Animation => T("Animations", "Animaciones"),
        BuildCategory.Shader => T("Shaders", "Shaders"),
        BuildCategory.Material => T("Materials", "Materiales"),
        BuildCategory.Scene => T("Scenes", "Escenas"),
        BuildCategory.Script => T("Code & assemblies", "Código y ensamblados"),
        BuildCategory.Native => T("Native libraries", "Bibliotecas nativas"),
        BuildCategory.Shared => T("Shared resources", "Recursos compartidos"),
        BuildCategory.Plugin => T("Plugins", "Plugins"),
        BuildCategory.AssetBundle => T("AssetBundles", "AssetBundles"),
        BuildCategory.Engine => T("Unity runtime", "Motor de Unity"),
        BuildCategory.Other => T("Other", "Otros"),
        BuildCategory.Prefab => T("Prefabs", "Prefabs"),
        BuildMetric.Output => T("Build files", "Archivos de salida"),
        BuildMetric.Packed => T("Packed assets", "Empaquetados"),
        BuildMetric.Bundles => T("Bundles", "Paquetes"),
        ChangeKind.Added => T("Added", "Añadido"),
        ChangeKind.Removed => T("Removed", "Quitado"),
        ChangeKind.Modified => T("Modified", "Modificado"),
        ChangeKind.Moved => T("Moved", "Movido"),
        BuildScope.FolderOnly => T("Folder only", "Solo carpeta"),
        BuildScope.Partial => T("Partial report", "Informe parcial"),
        BuildScope.Detailed => T("Detailed report", "Informe detallado"),
        BuildScope.BundleLayout => T("Bundle layout", "Mapa de paquetes"),
        Placement.Local => T("Local", "Local"),
        Placement.Remote => T("Remote", "Remoto"),
        Placement.Unknown => T("Unclassified", "Sin clasificar"),
        ResourceType.Texture => T("Texture", "Textura"),
        ResourceType.Audio => T("Audio", "Audio"),
        ResourceType.RenderTexture => T("RenderTexture", "RenderTexture"),
        ResourceType.Mesh => T("Mesh", "Malla"),
        ResourceType.Video => T("Video", "Vídeo"),
        ResourceType.Animation => T("Animation", "Animación"),
        ResourceType.Other => T("Other", "Otros"),
        FormatSupport.Typical => T("Within profile", "Admitido por el perfil"),
        FormatSupport.Unknown => T("Unverified", "Sin verificar"),
        FormatSupport.UnsupportedByProfile => T("Outside profile", "Fuera del perfil"),
        FormatSupport.CheckDevice => T("Check device", "Verificar dispositivo"),
        EvidenceQuality.Confirmed => T("Confirmed", "Confirmada"),
        EvidenceQuality.High => T("High", "Alta"),
        EvidenceQuality.Medium => T("Medium", "Media"),
        EvidenceQuality.Low => T("Low", "Baja"),
        EvidenceQuality.Insufficient => T("Insufficient data", "Datos insuficientes"),
        DataOrigin.Editor => T("Unity inventory", "Inventario de Unity"),
        DataOrigin.Sidecar => T("Importer metadata", "Metadatos del importador"),
        DataOrigin.FileHeader => T("File header", "Cabecera del archivo"),
        DataOrigin.Assumption => T("Simulation", "Simulación"),
        Risk.Low => T("Low", "Bajo"),
        Risk.Moderate => T("Moderate", "Moderado"),
        Risk.High => T("High", "Alto"),
        Risk.Unknown => T("Unknown", "Desconocido"),
        Effort.Low => T("Low", "Bajo"),
        Effort.Moderate => T("Moderate", "Moderado"),
        Effort.High => T("High", "Alto"),
        Impact.None => T("None expected", "Sin pérdida prevista"),
        Impact.Potential => T("Possible loss", "Posible pérdida"),
        Impact.Likely => T("Likely loss", "Pérdida probable"),
        Execution.Manual => T("Manual", "Manual"),
        Execution.Information => T("Information", "Información"),
        Execution.EditorReview => T("Review in Unity", "Revisar en Unity"),
        Execution.LocalReview => T("Review in Atlas", "Revisar en Atlas"),
        OrderMetric.Priority => T("Priority", "Prioridad"),
        OrderMetric.Source => T("Source size", "Tamaño fuente"),
        OrderMetric.Local => T("Local storage", "Espacio local"),
        OrderMetric.Build => T("Build size", "Compilación"),
        OrderMetric.Cpu => T("RAM", "RAM"),
        OrderMetric.Gpu => T("GPU", "GPU"),
        OrderMetric.Cost => T("Processing cost", "Procesamiento"),
        OrderMetric.Quality => T("Quality loss", "Pérdida de calidad"),
        OrderMetric.Risk => T("Risk", "Riesgo"),
        OrderMetric.Confidence => T("Confidence", "Confianza"),
        OrderMetric.Path => T("File path", "Ruta"),
        OrderMetric.Category => T("Category", "Categoría"),
        ChangeAction.Quarantine => T("Move to recovery", "Mover a recuperación"),
        ChangeAction.TextureLimit => T("Max texture size", "Tamaño máximo"),
        ChangeAction.TextureEncoding => T("Platform format", "Formato de plataforma"),
        ChangeAction.DisableMips => T("Sprite mipmaps (global)", "Mipmaps del sprite (global)"),
        ChangeAction.AudioLoad => T("Audio load type", "Tipo de carga"),
        ChangeAction.AudioFrequency => T("Sample rate", "Frecuencia de muestreo"),
        ChangeAction.MeshCompression => T("Mesh compression (global)", "Compresión de malla (global)"),
        ChangeAction.None => T("Review", "Revisar"),
        ActionState.Preparing => T("Backing up", "Respaldando"),
        ActionState.Prepared => T("Backup verified", "Respaldo verificado"),
        ActionState.Cancelled => T("Cancelled", "Cancelado"),
        ActionState.Applying => T("Applying", "Aplicando"),
        ActionState.Applied => T("Applied", "Aplicado"),
        ActionState.Restoring => T("Restoring", "Restaurando"),
        ActionState.Restored => T("Restored", "Restaurado"),
        ActionState.PartlyRestored => T("Partly restored", "Restauración parcial"),
        ActionState.Failed => T("Failed", "Falló"),
        ActionState.Interrupted => T("Interrupted", "Interrumpido"),
        ActionState.NeedsReview => T("Check recovery", "Revisar recuperación"),
        ActionState.AwaitingEditor => T("Awaiting Unity", "Pendiente en Unity"),
        ActionState.AwaitingUndo => T("Awaiting undo", "Reversión pendiente"),
        ActionState.EditorApplied => T("Verified in Unity", "Verificado en Unity"),
        ActionState.EditorFailed => T("Unity declined", "Rechazado en Unity"),
        DeviceFamily.MacOS => T("macOS", "macOS"),
        DeviceFamily.IOS => T("iOS", "iOS"),
        LoadPolicy.Unknown => T("Unspecified", "Sin especificar"),
        LoadPolicy.CompressedInMemory => T("Compressed in memory", "Comprimido en memoria"),
        LoadPolicy.DecompressOnLoad => T("Decompress on load", "Descomprimir al cargar"),
        LoadPolicy.Streaming => T("Streaming", "Streaming"),
        Rule r => RuleText(r).Title,
        _=>AutomationName(value)
    };

    public string Category(string key)=>Enum.TryParse<ResourceType>(key,out var k)?Name(k):key switch
    {
        "AssetBundle"=>"AssetBundles","Dependencies"=>T("Dependencies","Dependencias"),
        "Shader"=>"Shaders","Storage"=>T("Storage","Almacenamiento"),"Backups"=>T("Backups","Respaldos"),
        "Diagnostics"=>T("Diagnostics","Diagnóstico"),"Memory"=>T("Memory","Memoria"),
        "Geometry"=>T("Geometry","Geometría"),"Performance"=>T("Performance","Rendimiento"),
        "Assets"=>T("Assets","Recursos"),"Build"=>T("Build","Compilación"),_=>key
    };

    public string Source(string key)=>key switch
    {
        "Unity"=>"Unity BuildReport","Editor"=>"Editor · Play Mode",
        "DevelopmentPlayer"=>T("Development player","Build de desarrollo"),
        "Folder"=>T("Folder scan","Análisis de carpeta"),"Bundles"=>"AssetBundleManifest",
        "Development"=>T("Development","Desarrollo"),"Release"=>T("Production","Producción"),
        "Unknown"=>T("Unknown","Desconocido"),""=>"—",_=>key
    };

    public string Choices(IEnumerable<string> codes)=>string.Join(" ",codes.Distinct().Select(Message));
    public string ProfileLabel(string key)=>key switch
    {
        "Balanced"=>T(key,"Equilibrado"),"Maximum Quality"=>T(key,"Calidad máxima"),
        "Maximum Compression"=>T(key,"Compresión máxima"),"Low-End Hardware"=>T(key,"Hardware limitado"),
        "Mobile"=>T(key,"Móvil"),"Desktop"=>T(key,"Escritorio"),"Safe Cleanup"=>T(key,"Limpieza segura"),
        "Reduce Build Size"=>T(key,"Reducir compilación"),"Reduce Memory Usage"=>T(key,"Reducir memoria"),
        "Custom"=>T(key,"Personalizado"),_=>key
    };

    public string Proposed(Advice item)
    {
        var s=item.Suggestion;
        if(s.Action==ChangeAction.None && s.Value=="")return RuleText(item.Rule).Next;
        return string.Join(" · ",new[]{Name(s.Action),s.Action is ChangeAction.DisableMips or ChangeAction.MeshCompression?"":s.Target,
            s.Value}.Where(t=>t.Length>0));
    }
    public string Undo(Advice a)=>a.Execution switch
    {
        Execution.LocalReview=>T("Restore the verified file in History. A newer file blocks restoration.",
            "Restaura el archivo verificado en Historial. Un archivo posterior bloquea la restauración."),
        Execution.EditorReview=>T("Request undo in History and review it in Unity. The source, GUID and current metadata hash must match.",
            "Solicita la reversión en Historial y revísala en Unity. Deben coincidir la fuente, el GUID y el hash actual de los metadatos."),
        Execution.Information=>T("No file changes.","No modifica archivos."),
        _=>T("Keep the original and a verified backup before any manual edit. Restore the file and its sidecar together.",
            "Conserva el original y un respaldo verificado antes de editar. Restaura el archivo junto con sus metadatos.")
    };

    public string Settings(ResourceSpec r)
    {
        string shape=Configuration(r);
        var parts=new[]{r.Importer,r.Override,r.Use,r.Bundle,shape}.Where(x=>x.Length>0);
        return string.Join(" · ",parts);
    }
    public string Configuration(ResourceSpec r)
    {
        if(r.Texture is {} t)
        {
            var b=TextureCalculator.Format(t.Format);
            var size=t.Maximum>0?TextureCalculator.Compute(t):null;
            return $"{size?.Width??t.Width} × {size?.Height??t.Height}"+(t.Depth>1?" × "+t.Depth:"")+(t.Layers>1?" × "+t.Layers+" "+T("layers","capas"):"")+
                (t.Cube?" × 6":"")+" · "+t.Format+(b==null?"":$" · {b.Value.X}×{b.Value.Y} / {b.Value.Bytes} B · {b.Value.BitsPerPixel:0.##} bpp · {b.Value.Channels} ch")+
                (r.ActualFormat.Length>0?" · GPU "+r.ActualFormat:"")+
                $" · mip {Yes(t.Mipmaps)} · R/W {Yes(t.Readable)}"+(t.Maximum>0?" · max "+t.Maximum:"")+(t.Streaming?" · streaming":"");
        }
        if(r.Render is {} render)return $"{render.Color.Width} × {render.Color.Height} · {render.Color.Format} · {render.DepthFormat} · MSAA ×{render.Samples} · mip {Yes(render.Color.Mipmaps)} · Resolve {Yes(render.Resolve)}";
        if(r.Audio is {} a)return $"{a.Seconds:0.##} s · {a.Frames} × {a.Channels} ch · {a.Frequency} Hz · {a.Bits} bit · {a.Codec} · {Name(a.Load)} · {T("Preload","Precarga")} {Yes(a.Preload)}";
        if(r.Mesh is {} m)return $"{m.Vertices:N0} v · {m.Indices:N0} i × {m.IndexBits} bit · stride {string.Join(" + ",m.Strides)} B · R/W {Yes(m.Readable)} · {m.Compression} · {m.BlendShapes} blend shapes";
        if(r.Video is {} video)return $"{video.Width} × {video.Height} · {video.Seconds:0.##} s · {video.BitRate/1000000d:0.##} Mb/s";
        return "";
    }
}
