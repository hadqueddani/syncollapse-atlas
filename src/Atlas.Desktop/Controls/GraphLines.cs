using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Atlas.Desktop.Controls;

public sealed class GraphLines : Control
{
    public static readonly StyledProperty<int> PitchProperty = AvaloniaProperty.Register<GraphLines,int>(nameof(Pitch),67);
    public int Pitch { get => GetValue(PitchProperty); set => SetValue(PitchProperty,value); }
    public static readonly StyledProperty<int> InCountProperty = AvaloniaProperty.Register<GraphLines,int>(nameof(InCount));
    public static readonly StyledProperty<int> OutCountProperty = AvaloniaProperty.Register<GraphLines,int>(nameof(OutCount));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<GraphLines,IBrush?>(nameof(Ink));
    public int InCount { get => GetValue(InCountProperty); set => SetValue(InCountProperty,value); }
    public int OutCount { get => GetValue(OutCountProperty); set => SetValue(OutCountProperty,value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty,value); }
    static GraphLines() => AffectsRender<GraphLines>(InCountProperty,OutCountProperty,InkProperty,PitchProperty);
    public override void Render(DrawingContext context)
    {
        double unit = Bounds.Width / 3.6, center = Bounds.Height / 2;
        if (unit <= 0) return;
        var ink = Ink ?? Brushes.Silver;
        var pen = new Pen(ink,1.4);
        for(int side = 0; side < 2; side++)
        {
            int count = side == 0 ? InCount : OutCount;
            for(int i=0; i<count; i++)
            {
                double y = center + (i-(count-1)*.5)*Pitch;
                var a = side == 0 ? new Point(unit - 1,y) : new Point(2.3*unit-1,center);
                var b = side == 0 ? new Point(1.3*unit+1,center) : new Point(2.6*unit+1,y);
                var curve = new StreamGeometry();
                using (var stream = curve.Open())
                {
                    stream.BeginFigure(a,false);
                    stream.CubicBezierTo(new(a.X+.16*unit,a.Y),new(b.X-.16*unit,b.Y),b);
                    stream.EndFigure(false);
                }
                context.DrawGeometry(null,pen,curve);
                context.DrawEllipse(ink,null,a,2,2);
                context.DrawLine(pen, b, new Point(b.X-5,b.Y-3));
                context.DrawLine(pen, b, new Point(b.X-5,b.Y+3));
            }
        }
    }
}
