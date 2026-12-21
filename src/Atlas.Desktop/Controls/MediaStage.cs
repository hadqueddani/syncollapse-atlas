using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Atlas.Desktop.Controls;

public enum LayerMode { Wipe,Overlay,Difference,First,Second }

public interface IMediaDisplay:INotifyPropertyChanged
{
    bool Comparing {get;}
    bool IsSound {get;}
    bool CanSplit {get;}
    bool Playing {get;}
    bool ShowResult {get;}
    bool Alpha {get;}
    int FrameIndex {get;}
    double Split {get;set;}
    double Position {get;set;}
    float[]? BeforeWave {get;}
    float[]? AfterWave {get;}
    double WidthA=>1;
    double WidthB=>1;
    WriteableBitmap? BeforeImage {get;}
    WriteableBitmap? AfterImage {get;}
    WriteableBitmap? DifferenceImage=>null;
    LayerMode Layer=>LayerMode.Wipe;
}

/// <summary>Independent fit, one shared split line and timeline. The view model owns the decoded frame buffers.</summary>
public sealed class MediaStage:Control
{
    public static readonly StyledProperty<IBrush?> AccentProperty=AvaloniaProperty.Register<MediaStage,IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> NeutralProperty=AvaloniaProperty.Register<MediaStage,IBrush?>(nameof(Neutral));
    public IBrush? Accent {get=>GetValue(AccentProperty);set=>SetValue(AccentProperty,value);}
    public IBrush? Neutral {get=>GetValue(NeutralProperty);set=>SetValue(NeutralProperty,value);}
    static MediaStage()=>AffectsRender<MediaStage>(AccentProperty,NeutralProperty);
    IMediaDisplay? vm;
    bool dragging;
    static readonly IBrush shade=new SolidColorBrush(Color.FromArgb(18,150,160,180));
    public MediaStage()
    {
        ClipToBounds=true;
        AttachedToVisualTree+=(_,_)=>Connect(DataContext as IMediaDisplay);
        DetachedFromVisualTree+=(_,_)=>Connect(null);
        DataContextChanged+=(_,_)=>{if(TopLevel.GetTopLevel(this)!=null)Connect(DataContext as IMediaDisplay);};
    }
    void Connect(IMediaDisplay? value)
    {
        if(vm!=null)vm.PropertyChanged-=Invalidate;
        vm=value;
        if(value!=null)value.PropertyChanged+=Invalidate;
        InvalidateVisual();
    }
    void Invalidate(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is "" or nameof(IMediaDisplay.FrameIndex) or nameof(IMediaDisplay.BeforeImage) or
           nameof(IMediaDisplay.AfterImage) or nameof(IMediaDisplay.BeforeWave) or nameof(IMediaDisplay.AfterWave) or
           nameof(IMediaDisplay.Position) or nameof(IMediaDisplay.Split) or nameof(IMediaDisplay.ShowResult) or
           nameof(IMediaDisplay.Playing) or nameof(IMediaDisplay.Comparing) or nameof(IMediaDisplay.Layer) or nameof(IMediaDisplay.DifferenceImage))InvalidateVisual();
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if(vm==null || !vm.Comparing || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
        dragging=true;e.Pointer.Capture(this);Slide(e);
    }
    protected override void OnPointerMoved(PointerEventArgs e){if(dragging)Slide(e);}
    protected override void OnPointerReleased(PointerReleasedEventArgs e){dragging=false;e.Pointer.Capture(null);}
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e){dragging=false;base.OnPointerCaptureLost(e);}
    void Slide(PointerEventArgs e)
    {
        if(vm==null || Bounds.Width==0)return;
        double x=Math.Clamp(e.GetPosition(this).X/Bounds.Width*100,0,100);
        if(vm.IsSound)vm.Position=x;
        else if(vm.CanSplit)vm.Split=x;
        e.Handled=true;
    }
    public override void Render(DrawingContext context)
    {
        var bounds=new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Transparent,bounds);
        if(vm==null || Bounds.Width<1 || Bounds.Height<1)return;
        var accent=Accent??Brushes.SteelBlue;
        var neutral=Neutral??Brushes.Gray;
        double width=bounds.Width,height=bounds.Height;
        if(vm.IsSound)
        {
            bool pair=vm.AfterWave!=null && vm.Comparing;
            var peak=Math.Max(.05,Math.Max(vm.BeforeWave?.Max()??0,vm.AfterWave?.Max()??0));
            void Wave(float[]? values,double center,double scale,IBrush ink,double fraction)
            {
                if(values==null)return;
                context.DrawLine(new Pen(neutral,.6),new(0,center),new(width*fraction,center));
                int bars=(int)Math.Min(values.Length,Math.Max(1,width/2));
                double stride=width*fraction/bars;
                var pen=new Pen(ink,Math.Max(1,stride*.68));
                for(int i=0;i<bars;i++)
                {
                    float top=0;
                    for(int index=i*values.Length/bars;index<(i+1)*values.Length/bars;index++)
                        top=Math.Max(values[index],top);
                    double x=(i+.5)*stride,half=Math.Max(.5,scale*top/peak);
                    context.DrawLine(pen,new(x,center-half),new(x,center+half));
                }
            }
            Wave(vm.BeforeWave,pair?height*.25:height*.5,height*(pair?.225:.45),pair?neutral:accent,vm.WidthA);
            if(pair)Wave(vm.AfterWave,height*.75,height*.225,accent,vm.WidthB);
            double position=width*vm.Position/100;
            context.DrawLine(new Pen(accent,2),new(position,0),new(position,height));
            return;
        }
        if(vm.BeforeImage==null)return;
        Rect Fit(Bitmap bitmap)
        {
            var ratio=Math.Min(width/bitmap.Size.Width,height/bitmap.Size.Height);
            double w=bitmap.Size.Width*ratio,h=bitmap.Size.Height*ratio;
            return new((width-w)*.5,(height-h)*.5,w,h);
        }
        var area=Fit(vm.BeforeImage);
        if(vm.Alpha && vm.Layer!=LayerMode.Difference)
        {
            using var fit=context.PushClip(area);
            int pitch=vm.Comparing?14:10;
            for(double y=area.Y;y<area.Bottom;y+=pitch*2)
                for(double x=area.X;x<area.Right;x+=pitch*2)
                {
                    context.FillRectangle(shade,new(x,y,pitch,pitch));
                    context.FillRectangle(shade,new(x+pitch,y+pitch,pitch,pitch));
                }
        }
        if(vm.Layer==LayerMode.Overlay && vm.AfterImage is {} other)
        {
            context.DrawImage(vm.BeforeImage,area);
            using(context.PushOpacity(Math.Clamp(vm.Split*.01,0,1)))context.DrawImage(other,Fit(other));
        }
        else if(vm.Layer==LayerMode.Difference && vm.DifferenceImage is {} diff)context.DrawImage(diff,Fit(diff));
        else if(vm.Layer==LayerMode.Second && vm.AfterImage is {} next)context.DrawImage(next,Fit(next));
        else if(vm.Layer==LayerMode.First)context.DrawImage(vm.BeforeImage,area);
        else if(vm.Playing && vm.ShowResult && vm.AfterImage is { } movie)context.DrawImage(movie,Fit(movie));
        else if(vm.CanSplit && vm.Comparing && vm.AfterImage is { } result)
        {
            double point=width*vm.Split/100;
            using(context.PushClip(new Rect(0,0,point,height)))context.DrawImage(vm.BeforeImage,area);
            using(context.PushClip(new Rect(point,0,width-point,height)))context.DrawImage(result,Fit(result));
            context.DrawLine(new Pen(accent,1.5),new(point,0),new(point,height));
            context.FillRectangle(accent,new(point-3,height/2-13,6,26),2);
        }
        else context.DrawImage(vm.BeforeImage,area);
    }
}
