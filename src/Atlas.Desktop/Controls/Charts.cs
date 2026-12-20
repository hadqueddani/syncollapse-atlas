using System.Windows.Input;
using Atlas.Analytics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Atlas.Desktop.Controls;

public sealed class TreemapPanel : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(double.IsFinite(available.Width) ? available.Width : 600, double.IsFinite(available.Height) ? available.Height : 215);
        foreach (var child in Children) child.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var sizes = Children.Select(x => (x.DataContext as ChartRow)?.Bytes ?? 0L).ToList();
        var tiles = Treemap.Layout(sizes, finalSize.Width, finalSize.Height);
        for (int i = 0; i < tiles.Length; i++)
        {
            var tile = tiles[i];
            var child = Children[i];
            child.ClipToBounds = true;
            child.Arrange(new Rect(tile.X, tile.Y, tile.Width, tile.Height));
        }
        return finalSize;
    }
}

public sealed class GrowthChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<HistoryPoint>?> ItemsProperty =
        AvaloniaProperty.Register<GrowthChart, IReadOnlyList<HistoryPoint>?>(nameof(Items));
    public static readonly StyledProperty<HistoryPoint?> ComparisonProperty =
        AvaloniaProperty.Register<GrowthChart, HistoryPoint?>(nameof(Comparison));
    public static readonly StyledProperty<ICommand?> ChooseProperty = AvaloniaProperty.Register<GrowthChart, ICommand?>(nameof(Choose));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<GrowthChart, IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> RuleProperty = AvaloniaProperty.Register<GrowthChart, IBrush?>(nameof(Rule));
    public IReadOnlyList<HistoryPoint>? Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public HistoryPoint? Comparison { get => GetValue(ComparisonProperty); set => SetValue(ComparisonProperty, value); }
    public ICommand? Choose { get => GetValue(ChooseProperty); set => SetValue(ChooseProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public IBrush? Rule { get => GetValue(RuleProperty); set => SetValue(RuleProperty, value); }
    int hover = -1;
    static GrowthChart() => AffectsRender<GrowthChart>(ItemsProperty, ComparisonProperty, InkProperty, RuleProperty);
    public GrowthChart() { Focusable = true; Cursor = new Cursor(StandardCursorType.Hand); }

    int Nearest(double x) => Items is { Count: > 1 } a ? (int)Math.Clamp(Math.Round((x - 6) / Math.Max(Bounds.Width - 12, 1) * (a.Count - 1)), 0, a.Count - 1) : -1;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int index = Nearest(e.GetPosition(this).X);
        if (hover == index) return;
        hover = index;
        if (index >= 0) ToolTip.SetTip(this, Items![index].Detail);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        hover = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        int i = Nearest(e.GetPosition(this).X);
        if (i >= 0) Choose?.Execute(Items![i]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Items is not { Count: > 1 } data || e.Key is not (Key.Left or Key.Right)) return;
        int i = Math.Max(0, data.ToList().FindIndex(x => x == Comparison));
        Choose?.Execute(data[Math.Clamp(i + (e.Key == Key.Left ? -1 : 1), 0, data.Count - 2)]);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (Items is not { Count: > 1 } data || Bounds.Width < 14) return;
        double min = data.Min(d => d.Scan.Bytes), max = data.Max(d => d.Scan.Bytes);
        if (max == min) { min -= 1; max += 1; }
        var accent = Ink ?? Brushes.DodgerBlue;
        var rule = new Pen(Rule ?? Brushes.Gray);
        var line = new Pen(accent, 2);
        for (int j = 0; j < 3; j++)
        {
            var y = 8 + j * (Bounds.Height - 16) / 2;
            context.DrawLine(rule, new(0, y), new(Bounds.Width, y));
        }
        Point previous = default;
        for (int i = 0; i < data.Count; i++)
        {
            double x = 6 + i * (Bounds.Width - 12) / (data.Count - 1);
            double y = Bounds.Height - 8 - (data[i].Scan.Bytes - min) / (max - min) * (Bounds.Height - 16);
            var point = new Point(x, y);
            if (i > 0) context.DrawLine(line, previous, point);
            if (i == hover || data[i] == Comparison)
            {
                context.DrawLine(rule, new(x, 0), new(x, Bounds.Height));
                context.DrawEllipse(accent, null, point, 5, 5);
            }
            else if (data.Count < 30 || i == data.Count - 1) context.DrawEllipse(accent, null, point, 3, 3);
            previous = point;
        }
    }
}
