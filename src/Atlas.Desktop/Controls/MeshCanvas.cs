using System.Globalization;
using System.Numerics;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Atlas.Desktop.Controls;

/// <summary>Coalesces camera input. A stale frame is never applied to a different pair of models.</summary>
public sealed class MeshCanvas : Control
{
    MeshViewer? viewer;
    MeshRenderer renderer = new();
    MeshPicture? picture;
    WriteableBitmap? bitmap;
    CancellationTokenSource? request;
    MeshAsset? current, alternate;
    bool pending, painting, fast, dragging, panning, moved, scheduled;
    Point initial, last;
    readonly DispatcherTimer still = new() { Interval = TimeSpan.FromMilliseconds(135) };
    public MeshCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        AttachedToVisualTree += (_,_) => Attach(DataContext as MeshViewer);
        DetachedFromVisualTree += (_,_) => Attach(null);
        DataContextChanged += (_,_) => { if (TopLevel.GetTopLevel(this) != null) Attach(DataContext as MeshViewer); };
        still.Tick += (_,_) => { still.Stop(); Request(false); };
    }

    void Attach(MeshViewer? value)
    {
        if (viewer == value) return;
        if (viewer != null)
        {
            viewer.Redraw -= Request;
            viewer.Rendering = false;
        }
        still.Stop();
        Clear();
        viewer = value;
        if (viewer != null)
        {
            viewer.Redraw += Request;
            Request(false);
        }
    }

    void Clear()
    {
        request?.Cancel();
        current = alternate = null;
        pending = false;
        renderer = new();
        picture?.Dispose();
        picture = null;
        bitmap?.Dispose();
        bitmap = null;
        InvalidateVisual();
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (viewer != null && (change.Property == BoundsProperty || change.Property == IsVisibleProperty))
            Request(false);
    }

    void Request(bool motion)
    {
        if (viewer == null) return;
        if (current != viewer.Source?.Asset || alternate != viewer.Candidate)
        {
            Clear();
            current = viewer.Source?.Asset;
            alternate = viewer.Candidate;
        }
        if (current == null) return;
        pending = true;
        fast = motion;
        if (motion) { still.Stop(); still.Start(); }
        else still.Stop();
        if (painting || scheduled) return;
        scheduled = true;
        Dispatcher.UIThread.Post(() => { scheduled = false; _ = PaintAsync(); },DispatcherPriority.Render);
    }

    async Task PaintAsync()
    {
        if (painting) return;
        painting = true;
        try
        {
            while (pending && viewer is { } owner)
            {
                pending = false;
                if (Bounds.Width < 4 || Bounds.Height < 4 || !IsEffectivelyVisible) return;
                owner.Resize((float)(Bounds.Width/Bounds.Height));
                var state = owner.Snapshot(fast);
                if (state == null) return;
                var density = Math.Clamp(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1,1,2);
                double ratio = Math.Min(density, Math.Sqrt((fast ? 270000 : 2000000)/(Bounds.Width*Bounds.Height)));
                ratio = Math.Min(ratio, 4096/Math.Max(Bounds.Width,Bounds.Height));
                int w = Math.Max(2,(int)(Bounds.Width*ratio));
                int h = Math.Max(2,(int)(Bounds.Height*ratio));
                using var local = request = new CancellationTokenSource();
                owner.Rendering = true;
                MeshPicture? output = null;
                try
                {
                    output = await renderer.RenderAsync(state,w,h,local.Token);
                    if (owner != viewer || local.IsCancellationRequested) continue;
                    var image = FrameSurface.Update(output.Frame,bitmap);
                    if (image != bitmap) bitmap?.Dispose();
                    bitmap = image;
                    picture?.Dispose();
                    picture = output;
                    output = null;
                    owner.RenderError = "";
                    owner.FrameNote = picture.TextureLimit ? owner.L.T("Some textures unavailable","Algunas texturas no disponibles") :
                        $"{w} × {h}    ·    CPU {picture.Milliseconds:0.0} ms";
                    InvalidateVisual();
                }
                catch (OperationCanceledException) when (local.IsCancellationRequested) { }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    if (owner == viewer && !local.IsCancellationRequested)
                    {
                        owner.RenderError = owner.L.MediaError(MediaException.Reason(e));
                        picture?.Dispose(); picture = null;
                        bitmap?.Dispose(); bitmap = null;
                        InvalidateVisual();
                    }
                }
                finally
                {
                    output?.Dispose();
                    request = null;
                    if (viewer == owner && !pending) owner.Rendering = false;
                }
            }
        }
        finally { painting = false; }
    }

    internal MeshHit? Pick(Point p) => picture?.Pick((int)(p.X/Bounds.Width*picture.Width),(int)(p.Y/Bounds.Height*picture.Height));
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (viewer == null) return;
        var p = e.GetCurrentPoint(this);
        if (!p.Properties.IsLeftButtonPressed && !p.Properties.IsMiddleButtonPressed) return;
        Focus();
        initial = last = p.Position;
        dragging = true; moved = false;
        panning = p.Properties.IsMiddleButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Pointer.Capture(this);
        e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!dragging || viewer == null) return;
        var p = e.GetPosition(this);
        if (!moved && Math.Abs(p.X-initial.X)+Math.Abs(p.Y-initial.Y) < 3) return;
        moved = true;
        var dx = (float)((p.X-last.X)/Math.Max(1,Bounds.Height));
        var dy = (float)((p.Y-last.Y)/Math.Max(1,Bounds.Height));
        last = p;
        viewer.Move(panning ? viewer.Camera.Slide(dx,dy) : viewer.Camera.Orbit(dx*4,dy*4),true);
        e.Handled = true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!dragging) return;
        dragging = false;
        if (!moved && !panning && viewer != null)
        {
            var hit = Pick(e.GetPosition(this));
            viewer.Select(hit?.Part ?? -1, hit);
        }
        if (moved) Request(false);
        e.Pointer.Capture(null);
        e.Handled = true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (dragging) Request(false);
        dragging = false;
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (viewer == null || e.Delta.Y == 0) return;
        viewer.Move(viewer.Camera.Zoom(MathF.Pow(.865f,(float)e.Delta.Y)),true);
        e.Handled = true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (viewer == null || (e.KeyModifiers & (KeyModifiers.Alt | KeyModifiers.Control)) != 0) return;
        var camera = viewer.Camera;
        void Move(float x,float y) => viewer.Move(e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            ? camera.Slide(x*.05f,y*.05f) : camera.Orbit(x*.12f,y*.12f),true);
        switch (e.Key)
        {
            case Key.Left: Move(-1,0); break;
            case Key.Right: Move(1,0); break;
            case Key.Up: Move(0,-1); break;
            case Key.Down: Move(0,1); break;
            case Key.Add or Key.OemPlus: viewer.Move(camera.Zoom(.84f)); break;
            case Key.Subtract or Key.OemMinus: viewer.Move(camera.Zoom(1.19f)); break;
            case Key.F: viewer.Look("Fit"); break;
            case Key.Home: viewer.Look("Home"); break;
            case Key.D1 or Key.NumPad1: viewer.Look("Front"); break;
            case Key.D3 or Key.NumPad3: viewer.Look("Side"); break;
            case Key.D7 or Key.NumPad7: viewer.Look("Top"); break;
            case Key.D5 or Key.NumPad5: viewer.ToggleProjection(); break;
            case Key.G: viewer.Grid = !viewer.Grid; break;
            case Key.Space: viewer.Switch(); break;
            case Key.Escape: viewer.Select(-1); break;
            default: return;
        }
        e.Handled = true;
    }

    static readonly IBrush tint = new SolidColorBrush(Color.FromRgb(80,165,255));
    static readonly IBrush paper = new SolidColorBrush(Color.FromRgb(235,241,247));
    static readonly IBrush dark = new SolidColorBrush(Color.FromRgb(26,36,49));
    public override void Render(DrawingContext g)
    {
        var region = new Rect(Bounds.Size);
        g.FillRectangle(Brushes.Transparent, region);
        if (bitmap == null || picture == null || viewer == null) return;
        g.DrawImage(bitmap, region);
        var view = picture.View;
        bool light = view.Backdrop == MeshBackdrop.White || view.Backdrop == MeshBackdrop.Theme && view.Light;
        var ink = light ? dark : paper;
        if (viewer.Axes && Bounds.Width > 180 && Bounds.Height > 140)
        {
            var o = new Point(Bounds.Width-45,Bounds.Height-45);
            var cam = view.Camera;
            void Axis(Vector3 direction, string label, IBrush brush)
            {
                var t = new Avalonia.Vector(Vector3.Dot(direction,cam.Right), -Vector3.Dot(direction,cam.Up));
                if (t.Length < .22) return;
                g.DrawLine(new Pen(brush,1.25), o, o+t*20);
                var text = new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),10,brush);
                var at = o+t*29;
                g.DrawText(text,new(at.X-text.Width/2,at.Y-text.Height/2));
            }
            Axis(Vector3.UnitX,"X",ink);
            Axis(Vector3.UnitY,"Y",tint);
            Axis(Vector3.UnitZ,"Z",ink);
            g.DrawEllipse(ink,null,o,2,2);
        }
        void Mark(Vector3 point)
        {
            var at = picture.Project(point);
            if (at is not { } value || viewer.DisplayB || viewer.Split && value.X >= picture.Width/2) return;
            g.DrawEllipse(tint,new Pen(dark,1.1),new Point(value.X*Bounds.Width/picture.Width,
                value.Y*Bounds.Height/picture.Height),3,3);
        }
        if (viewer.Hit is { Candidate:false } focus) Mark(focus.Point);
        foreach (var pt in viewer.Markers) Mark(pt);
    }
}
