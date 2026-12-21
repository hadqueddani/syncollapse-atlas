using System.Globalization;
using System.Windows.Input;
using Atlas.Engineering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Atlas.Desktop.Controls;

/// <summary>Aligned frame-domain traces. Elapsed time labels come from the recorded durations.</summary>
public sealed class FrameTimeline : Control
{
    public static readonly StyledProperty<FrameGraph?> PlotProperty=AvaloniaProperty.Register<FrameTimeline,FrameGraph?>(nameof(Plot));
    public static readonly StyledProperty<int> AtProperty=AvaloniaProperty.Register<FrameTimeline,int>(nameof(At));
    public static readonly StyledProperty<FrameSpan> SelectionProperty=AvaloniaProperty.Register<FrameTimeline,FrameSpan>(nameof(Selection));
    public static readonly StyledProperty<ICommand?> MoveProperty=AvaloniaProperty.Register<FrameTimeline,ICommand?>(nameof(Move));
    public static readonly StyledProperty<IBrush?> InkProperty=AvaloniaProperty.Register<FrameTimeline,IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> LineProperty=AvaloniaProperty.Register<FrameTimeline,IBrush?>(nameof(Line));
    public static readonly StyledProperty<IBrush?> AccentProperty=AvaloniaProperty.Register<FrameTimeline,IBrush?>(nameof(Accent));
    public FrameGraph? Plot {get=>GetValue(PlotProperty);set=>SetValue(PlotProperty,value);}
    public int At {get=>GetValue(AtProperty);set=>SetValue(AtProperty,value);}
    public FrameSpan Selection {get=>GetValue(SelectionProperty);set=>SetValue(SelectionProperty,value);}
    public ICommand? Move {get=>GetValue(MoveProperty);set=>SetValue(MoveProperty,value);}
    public IBrush? Ink {get=>GetValue(InkProperty);set=>SetValue(InkProperty,value);}
    public IBrush? Line {get=>GetValue(LineProperty);set=>SetValue(LineProperty,value);}
    public IBrush? Accent {get=>GetValue(AccentProperty);set=>SetValue(AccentProperty,value);}
    const double Right=12, Top=16, Bottom=23;
    double Left=>Plot is {} p && Bounds.Height<Top+Bottom+31*p.Traces.Length?162:106;
    double PlotWidth=>Math.Max(1,Bounds.Width-Left-Right);
    int hover=-1,anchor=-1;
    bool panning;
    FrameGraph? cached;
    Size size;
    readonly List<(StreamGeometry? Shape,double Low,double High)> shapes=[];
    static FrameTimeline()=>AffectsRender<FrameTimeline>(PlotProperty,AtProperty,SelectionProperty,InkProperty,LineProperty,AccentProperty);
    public FrameTimeline(){Focusable=true;ClipToBounds=true;Cursor=new Cursor(StandardCursorType.Cross);}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        cached=null;
        shapes.Clear();
        hover=anchor=-1;
        base.OnDetachedFromVisualTree(e);
    }
    int Index(double x)=>Plot is not {} p?-1:p.Span.Start+Math.Clamp((int)((x-Left)*p.Span.Count/PlotWidth),0,p.Span.Count-1);
    double X(int index)=>Left+(index-Plot!.Span.Start+.5)*PlotWidth/Plot.Span.Count;
    void Send(FrameGesture action,int at=0,double value=0)=>Move?.Execute(new FrameRequest(action,at,value));
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if(Plot==null || e.Delta.Y==0)return;
        int i=Index(e.GetPosition(this).X);
        if(e.KeyModifiers.HasFlag(KeyModifiers.Shift))Send(FrameGesture.Scroll,i,-Math.Sign(e.Delta.Y)*Math.Max(1,Plot.Span.Count/5));
        else Send(FrameGesture.Zoom,i,e.Delta.Y>0?.55:1.8);
        e.Handled=true;
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if(Plot==null)return;
        Focus();
        if(e.ClickCount>=2){Send(FrameGesture.Reset);e.Handled=true;return;}
        var point=e.GetCurrentPoint(this);
        panning=point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed;
        hover=anchor=Index(point.Position.X);
        e.Pointer.Capture(this);e.Handled=true;InvalidateVisual();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int i=Index(e.GetPosition(this).X);
        if(i==hover)return;
        hover=i;InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(anchor<0)return;
        int i=Index(e.GetPosition(this).X);
        int from=anchor;anchor=-1;
        e.Pointer.Capture(null);
        if(i<0)return;
        if(panning)Send(FrameGesture.Scroll,from,from-i);
        else if(i==from || Math.Abs(X(i)-X(from))<3)Send(FrameGesture.Focus,i);
        else Send(FrameGesture.Select,from,i);
        e.Handled=true;
        InvalidateVisual();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {base.OnPointerCaptureLost(e);anchor=-1;InvalidateVisual();}
    protected override void OnPointerExited(PointerEventArgs e)
    {base.OnPointerExited(e);if(anchor<0){hover=-1;InvalidateVisual();}}
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(Plot is not {} p)return;
        switch(e.Key)
        {
            case Key.Home:Send(FrameGesture.Focus,p.Span.Start);break;
            case Key.End:Send(FrameGesture.Focus,p.Span.End-1);break;
            case Key.Left:case Key.Right:
                int d=e.Key==Key.Left?-1:1;
                if(e.KeyModifiers.HasFlag(KeyModifiers.Shift))Send(FrameGesture.Extend,At,d);
                else Send(FrameGesture.Step,At,d);
                break;
            case Key.Up:case Key.Add:case Key.OemPlus:Send(FrameGesture.Zoom,At,.5);break;
            case Key.Down:case Key.Subtract:case Key.OemMinus:Send(FrameGesture.Zoom,At,2);break;
            case Key.PageUp:case Key.PageDown:Send(FrameGesture.Scroll,At,(e.Key==Key.PageUp?-1:1)*p.Span.Count*.75);break;
            case Key.D0:Send(FrameGesture.Reset);break;
            default:return;
        }
        e.Handled=true;
    }
    void Trace(FrameTrace trace,double top,double height)
    {
        var data=trace.Data;
        double low=double.MaxValue,high=0;
        foreach(var b in data)
        {
            if(!b.Available)continue;
            low=Math.Min(low,trace.Scale(trace.Rate?b.High:b.Low));
            high=Math.Max(high,trace.Scale(trace.Rate?b.Low:b.High));
        }
        if(low==double.MaxValue){shapes.Add((null,0,1));return;}
        if(trace.Counter!=FrameMetric.Used || high<=low)low=0;
        high=Math.Max(high,low+1);
        double Y(long sample)=>top+height-(trace.Scale(sample)-low)*height/(high-low);
        var shape=new StreamGeometry();
        using var ctx=shape.Open();
        bool connected=false;
        foreach(var b in data)
        {
            if(!b.Available)
            {
                if(connected)ctx.EndFigure(false);
                connected=false;continue;
            }
            bool first=b.LowIndex<=b.HighIndex;
            var point=new Point(X(first?b.LowIndex:b.HighIndex),Y(first?b.Low:b.High));
            if(!connected){ctx.BeginFigure(point,false);connected=true;}
            else ctx.LineTo(point);
            if(b.LowIndex!=b.HighIndex)ctx.LineTo(new(X(first?b.HighIndex:b.LowIndex),Y(first?b.High:b.Low)));
            else if(data.Length==1)ctx.LineTo(new(point.X+2,point.Y));
        }
        if(connected)ctx.EndFigure(false);
        shapes.Add((shape,low,high));
    }

    public override void Render(DrawingContext g)
    {
        g.DrawRectangle(Brushes.Transparent,null,new Rect(Bounds.Size));
        if(Plot is not {} p || Bounds.Height<72 || Bounds.Width<175 || p.Traces.Length==0)return;
        var ink=Ink??Brushes.Gray;
        var accent=Accent??Brushes.SteelBlue;
        var pen=new Pen(Line??Brushes.Gray,1);
        double bottom=Bounds.Height-Bottom,h=(bottom-Top)/p.Traces.Length;
        var face=new Typeface("Segoe UI");
        void Text(string text,double x,double y,IBrush color,double fs=11)
        {
            var f=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,fs,color);
            g.DrawText(f,new Point(Math.Max(0,Math.Min(x,Bounds.Width-f.Width-2)),y));
        }
        if(cached!=p || size!=Bounds.Size)
        {
            cached=p;size=Bounds.Size;
            shapes.Clear();
            for(int i=0;i<p.Traces.Length;i++)Trace(p.Traces[i],Top+i*h+5,h-10);
        }
        int index=hover>=p.Span.Start && hover<p.Span.End?hover:At;
        var range=anchor>=0 && hover>=0 && !panning?new FrameSpan(Math.Min(anchor,hover),Math.Max(anchor,hover)+1):Selection;
        if(range.Count<p.Series.Count && range.End>p.Span.Start && range.Start<p.Span.End)
        {
            double x=Left+Math.Max(0,range.Start-p.Span.Start)*PlotWidth/p.Span.Count;
            double end=Left+Math.Min(p.Span.Count,range.End-p.Span.Start)*PlotWidth/p.Span.Count;
            using(g.PushOpacity(.13))g.DrawRectangle(accent,null,new Rect(x,Top,Math.Max(1,end-x),bottom-Top));
        }
        for(int i=0;i<=5;i++)
        {
            double x=Left+PlotWidth*i/5;
            g.DrawLine(pen,new(x,Top),new(x,bottom));
            double sec=p.Series.SecondsAt(p.Span.Start+(int)((long)i*p.Span.Count/5));
            Text(sec.ToString("0.###",p.Language.Culture)+" s",x-20,bottom+4,ink,10.5);
        }
        for(int i=0;i<p.Traces.Length;i++)
        {
            var trace=p.Traces[i];
            var (shape,low,high)=shapes[i];
            double top=Top+i*h;
            g.DrawLine(pen,new(0,top+h),new(Bounds.Width,top+h));
            string value="—";
            if(index>=0 && index<p.Series.Count && p.Series[index,trace.Counter] is long v)
                value=trace.Rate?trace.Scale(v).ToString("0.#",p.Language.Culture):p.Language.Counter(trace.Counter,v);
            if(h>=31)
            {
                Text(trace.Title,2,top+h/2-15,ink);
                Text(value,2,top+h/2,shape==null?ink:accent,11.5);
            }
            else
            {
                Text(trace.Title,2,top+h/2-7,ink);
                Text(value,85,top+h/2-7,shape==null?ink:accent);
            }
            if(shape==null)
            {
                Text(p.Language.T("Unavailable","Sin dato"),Left+10,top+h/2-7,ink);
                continue;
            }
            double? target=trace.Rate?p.Budget.Target:p.Budget.Limit(trace.Counter);
            if(target>low && target<high)
            {
                double y=top+h-5-(target.Value-low)*(h-10)/(high-low);
                using(g.PushOpacity(.45))g.DrawLine(new Pen(ink,1,DashStyle.Dash),new(Left,y),new(Bounds.Width-Right,y));
            }
            g.DrawGeometry(null,new Pen(accent,1.25),shape);
        }
        foreach(int i in p.Scenes)g.DrawLine(new Pen(ink,1,DashStyle.Dash),new(X(i),1),new(X(i),bottom));
        foreach(int i in p.Markers)g.DrawEllipse(ink,null,new(X(i),7),2.5,2.5);
        foreach(int i in p.Peaks)g.DrawLine(new Pen(accent,1.6),new(X(i),10),new(X(i),16));
        if(At>=p.Span.Start && At<p.Span.End)g.DrawLine(new Pen(ink,1.35),new(X(At),Top),new(X(At),bottom));
        if(hover>=p.Span.Start && hover<p.Span.End)g.DrawLine(new Pen(accent,1),new(X(hover),1),new(X(hover),bottom));
        if(IsFocused)g.DrawRectangle(null,new Pen(accent,1),new Rect(Bounds.Size).Deflate(1));
    }
}
