using System.Globalization;
using Atlas.Core;

namespace Atlas.Desktop;

public sealed partial class Words(bool spanish)
{
    public bool Spanish { get; } = spanish;
    public Engineering.EngineeringLanguage E {get;}=new(spanish);
    public string BuildTool=>T("Build Analyzer","Compilaciones");
    public string MemoryTool=>T("Memory Analyzer","Memoria");
    public string SmartTool=>T("Smart Optimization","Optimización");
    public string T(string en, string es) => Spanish ? es : en;
    public string Date(long ticks) => ticks <= 0 || ticks > DateTime.MaxValue.Ticks ? "—" :
        new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM yyyy  HH:mm", CultureInfo.GetCultureInfo(Spanish ? "es-PE" : "en-US"));
    public string SizeOf(Project? p) => p?.ScannedUtc > 0 ? Units.Size(p.TotalBytes) : Unscanned;
    public string PipelineName(string engine) => !Spanish ? engine : engine.Replace("Unknown", "Sin determinar")
        .Replace("(default)", "(predeterminado)").Replace("(inferred)", "(inferido)").Replace("(package)", "(paquete)");
    public string Error(Exception error) => error switch
    {
        Atlas.Engineering.EngineeringException eng=>E.Message(eng.Code),
        Atlas.Optimizer.MediaException issue => MediaError(issue.Code),
        OperationCanceledException => Cancelled,
        UnauthorizedAccessException => T("Access denied. Check folder permissions.", "Acceso denegado. Revisa los permisos de la carpeta."),
        DirectoryNotFoundException => T("The folder is missing or unavailable.", "No se encuentra la carpeta o no está disponible."),
        FileNotFoundException when error.Message is "Git is unavailable. Select the Git executable in Settings." or "Choose a trusted FFmpeg executable in Settings." or "Matching Unity Editor not found." => Reason(error.Message),
        FileNotFoundException => T("File or executable unavailable. Check the path in Settings.", "Archivo o ejecutable no disponible. Revisa la ruta en Ajustes."),
        InvalidDataException or InvalidOperationException or IOException or ArgumentException => Reason(error.Message),
        _ => T("Operation failed. See the local log in Settings.", "La operación falló. Consulta el registro local en Ajustes.") + "  " + error.GetType().Name
    };
}
