using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Atlas.Desktop.Controls;

/// <summary>Atlas's small line icons use a common 24-unit drawing grid.</summary>
public sealed class Glyph : Control
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<Glyph, string>(nameof(Kind), "File");
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<Glyph, IBrush?>(nameof(Ink));
    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    static Glyph() => AffectsRender<Glyph>(KindProperty, InkProperty, TextElement.ForegroundProperty);
    static readonly Dictionary<string, string> Icons = new()
    {
        ["Optimizer"]="M2 12H8M5 9L8 12L5 15 M22 12H16M19 9L16 12L19 15 M10 3V21 M14 3V21",
        ["Queue"]="M2 5H5V8H2Z M2 12H5V15H2Z M9 6.5H22 M9 13.5H22 M9 20H18",
        ["History"]="M3 10A9 9 0 1 1 5 18 M3 4V10H9 M12 7V12L16 14",
        ["Presets"]="M3 4H21V19H3Z M9 4V19 M13 9H18 M13 14H16",
        ["Overview"]="M3 3H11V13H3Z M15 3H21V8H15Z M3 17H11V21H3Z M15 12H21V21H15Z",
        ["Projects"]="M2 6V4H9L12 7H22V20H2Z M2 10H22",
        ["Folder"]="M2 6V4H9L12 7H22V20H2Z",
        ["Assets"]="M12 2L21 7V17L12 22L3 17V7Z M3 7L12 12L21 7 M12 12V22 M7.5 4.5L16.5 9.5",
        ["Builds"]="M3 15V6H21V15Z M7 18H17 M10 21H14 M7 10H9V12H7Z M12 10H17",
        ["Memory"]="M5 5H19V19H5Z M9 9H15V15H9Z M8 2V5 M12 2V5 M16 2V5 M8 19V22 M12 19V22 M16 19V22 M2 8H5 M2 12H5 M2 16H5 M19 8H22 M19 12H22 M19 16H22",
        ["Smart"]="M3 19H8 M12 19H21 M8 17H12V21H8Z M3 12H14 M18 12H21 M14 10H18V14H14Z M3 5H6 M10 5H21 M6 3H10V7H6Z",
        ["Performance"]="M3 17A10 10 0 0 1 21 17 M5 11L7 12 M12 6V9 M19 11L17 12 M10 17L16 10 M10 17A2 2 0 1 0 14 17A2 2 0 1 0 10 17",
        ["Swap"]="M3 7H20L16 3 M21 17H4L8 21",
        ["Intelligence"]="M3 10L10 6L17 10L10 14Z M3 10V17L10 21V14 M17 10V15 M10 21L14 19 M19 2V8 M16 5H22 M16 17H22 M19 14V20",
        ["Diff"]="M3 3H10V21H3Z M14 3H21V21H14Z M5 9H8 M16 14H19 M17.5 12.5V15.5",
        ["Automation"]="M3 3H9V9H3Z M15 15H21V21H15Z M9 6H18V12L15 9 M15 18H6V12L9 15",
        ["Frame"]="M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15 M8 8H16V16H8Z",
        ["Projection"]="M4 6L20 3V21L4 18Z M9 5V19 M4 12H20",
        ["Ruler"]="M2 16L16 2L22 8L8 22Z M13 5L16 8 M10 8L12 10 M7 11L10 14 M4 14L6 16",
        ["Models"]="M12 2L22 8V17L12 22L2 17V8Z M12 2V22 M2 8L22 17 M22 8L2 17",
        ["Export"]="M12 15V3 M7 8L12 3L17 8 M4 14V20H20V14",
        ["Import"]="M12 3V14 M7 9L12 14L17 9 M4 14V20H20V14",
        ["Compare"]="M3 6H17 M14 3L17 6L14 9 M21 18H7 M10 15L7 18L10 21 M4 12H9 M15 12H20",
        ["Storage"]="M3 3H21V21H3Z M13 3V21 M13 10H21 M3 15H13",
        ["Dependencies"]="M3 3H10V10H3Z M14 14H21V21H14Z M3 15H8V20H3Z M15 4H20V9H15Z M10 7H15 M6 10V15 M17 9V14",
        ["VersionControl"]="M6 3A2.5 2.5 0 1 1 5.99 3 M6 8V16 M6 16A2.5 2.5 0 1 1 5.99 16 M18 4A2.5 2.5 0 1 1 17.99 4 M18 9C18 16 6 10 6 16",
        ["Backups"]="M3 11A9 9 0 1 1 5 18 M3 5V11H9 M12 7V12L16 14",
        ["Diagnostics"]="M2 12H6L9 5L14 19L17 12H22",
        ["Settings"]="M10 2H14L14.6 4.6L16.1 5.5L18.7 4.7L20.7 8.2L18.7 10V14L20.7 15.8L18.7 19.3L16.1 18.5L14.6 19.4L14 22H10L9.4 19.4L7.9 18.5L5.3 19.3L3.3 15.8L5.3 14V10L3.3 8.2L5.3 4.7L7.9 5.5L9.4 4.6Z M8.6 12A3.4 3.4 0 1 1 15.4 12A3.4 3.4 0 1 1 8.6 12Z",
        ["Plus"]="M12 4V20 M4 12H20",
        ["Open"]="M13 4H20V11 M20 4L10 14 M11 5H4V20H19V13",
        ["Copy"]="M9 9H20V21H9Z M6 15H4V3H15V6",
        ["Search"]="M10 3A7 7 0 1 1 9.99 3 M15 15L21 21",
        ["Scan"]="M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15 M4 12H20",
        ["Command"]="M8 8H5.5A2.5 2.5 0 1 1 8 5.5V18.5A2.5 2.5 0 1 1 5.5 16H18.5A2.5 2.5 0 1 1 16 18.5V5.5A2.5 2.5 0 1 1 18.5 8Z",
        ["Panel"]="M3 4H21V20H3Z M14 4V20",
        ["Menu"]="M3 6H21 M3 12H21 M3 18H21",
        ["Arrow"]="M5 12H19 M13 6L19 12L13 18",
        ["Close"]="M6 6L18 18 M6 18L18 6",
        ["Check"]="M3 12L9 18L21 6",
        ["Refresh"]="M3 12A9 9 0 1 1 6 19 M3 6V12H9",
        ["File"]="M5 2H14L20 8V22H5Z M14 2V8H20 M9 13H16 M9 17H14",
        ["Script"]="M7 6L2 12L7 18 M17 6L22 12L17 18 M14 3L10 21",
        ["Texture"]="M3 4H21V20H3Z M3 17L9 11L13 15L16 12L21 17 M16 7A1.5 1.5 0 1 1 15.99 7",
        ["Audio"]="M8 17V5L20 3V15 M8 9L20 7 M8 17A3 3 0 1 1 2 19A3 3 0 1 1 8 17 M20 15A3 3 0 1 1 14 17A3 3 0 1 1 20 15",
        ["Video"]="M2 5H16V19H2Z M16 10L22 6V18L16 14",
        ["Scene"]="M3 5H21V19H3Z M4 18L11 9L15 14L17 12L21 17",
        ["Material"]="M12 2A10 10 0 1 1 11.99 2 M3 14C13 17 17 10 17 4",
        ["Animation"]="M3 5H21V19H3Z M10 9L15 12L10 15Z",
        ["List"]="M3 5H5 M8 5H21 M3 12H5 M8 12H21 M3 19H5 M8 19H21",
        ["Grid"]="M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z",
        ["Info"]="M12 2A10 10 0 1 1 11.99 2 M12 11V17 M12 7V8",
        ["Warning"]="M12 3L22 21H2Z M12 10V14 M12 17V17.1",
        ["Play"]="M6 3L21 12L6 21Z",
        ["Stop"]="M5 5H19V19H5Z",
        ["Back"]="M19 12H5 M11 6L5 12L11 18",
        ["Down"]="M6 9L12 15L18 9",
        ["Up"]="M6 15L12 9L18 15",
        ["Brand"]="M6 51L27 10H37L16 51Z M41 18L58 51H47L36 29Z M22 51L32 32L42 51Z"
    };
    static readonly Dictionary<string, Geometry> Cache = [];
    public override void Render(DrawingContext context)
    {
        var key = Kind switch
        {
            "Model" or "Prefab" => "Assets", "Shader" => "Script", "Plugin" => "Settings",
            "Error" => "Warning", "Information" => "Info", null => "File", _ => Kind
        };
        if (!Icons.ContainsKey(key)) key = "File";
        if (!Cache.TryGetValue(key, out var shape)) Cache[key] = shape = Geometry.Parse(Icons[key]);
        bool brand = key == "Brand";
        double scale = Math.Min(Bounds.Width, Bounds.Height) / (brand ? 64 : 24);
        if (scale <= 0) return;
        var brush = Ink ?? GetValue(TextElement.ForegroundProperty) ?? Brushes.Gray;
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            if (brand) context.DrawGeometry(brush, null, shape);
            else context.DrawGeometry(null, new Pen(brush, 1.75, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), shape);
        }
    }
}
