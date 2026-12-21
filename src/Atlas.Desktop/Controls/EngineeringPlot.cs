using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Atlas.Desktop.Controls;

/// <summary>One point per reading, keyboard-accessible. Missing counters break the line.</summary>
public sealed class EngineeringPlot : Control
{
    public static readonly StyledProperty<PlotPoint[]?> ItemsProperty=AvaloniaProperty.Register<EngineeringPlot,PlotPoint[]?>(nameof(Items));
    public static readonly StyledProperty<int> SelectedProperty=AvaloniaProperty.Register<EngineeringPlot,int>(nameof(Selected),-1);
    public static readonly StyledProperty<ICommand?> ChooseProperty=AvaloniaProperty.Register<EngineeringPlot,ICommand?>(nameof(Choose));
    public static readonly StyledProperty<IBrush?> InkProperty=AvaloniaProperty.Register<EngineeringPlot,IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> RuleProperty=AvaloniaProperty.Register<EngineeringPlot,IBrush?>(nameof(Rule));
    public PlotPoint[]? Items {get=>GetValue(ItemsProperty);set=>SetValue(ItemsProperty,value);}
    public int Selected {get=>GetValue(SelectedProperty);set=>SetValue(SelectedProperty,value);}
    public ICommand? Choose {get=>GetValue(ChooseProperty);set=>SetValue(ChooseProperty,value);}
    public IBrush? Ink {get=>GetValue(InkProperty);set=>SetValue(InkProperty,value);}
    public IBrush? Rule {get=>GetValue(RuleProperty);set=>SetValue(RuleProperty,value);}
    int highlight=-1;
    static EngineeringPlot()=>AffectsRender<EngineeringPlot>(ItemsProperty,SelectedProperty,InkProperty,RuleProperty);
    public EngineeringPlot(){Focusable=true;Cursor=new Cursor(StandardCursorType.Hand);ClipToBounds=true;}
    int Nearest(double x)=>Items is {Length:>0} points?
        (int)Math.Clamp(Math.Round((x-8)/Math.Max(1,Bounds.Width-16)*(points.Length-1)),0,points.Length-1):-1;
    void Highlight(int index)
    {
        highlight=index;
        ToolTip.SetTip(this,index>=0 && Items!=null && index<Items.Length?Items[index].Detail:null);
        InvalidateVisual();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int index=Nearest(e.GetPosition(this).X);
        if(index!=highlight)Highlight(index);
    }
    protected override void OnPointerExited(PointerEventArgs e){base.OnPointerExited(e);Highlight(-1);}
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        int i=Nearest(e.GetPosition(this).X);
        if(i>=0 && Items!=null){Focus();Choose?.Execute(Items[i]);}
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(Items is not {Length:>0} entries)return;
        int i=e.Key switch
        {
            Key.Left=>Math.Max(0,Selected-1),Key.Right=>Math.Min(entries.Length-1,Selected+1),
            Key.Home=>0,Key.End=>entries.Length-1,_=>-1
        };
        if(i>=0){Highlight(i);Choose?.Execute(entries[i]);e.Handled=true;}
    }
    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent,null,new Rect(Bounds.Size));
        if(Items is not {Length:>0} entries || Bounds.Width<17 || Bounds.Height<18)return;
        double hi=entries.Max(x=>x.Bytes)??1,lo=entries.Min(x=>x.Bytes)??0;
        if(hi==lo){if(hi>0)lo=0;else hi=1;}
        var accent=Ink??Brushes.SteelBlue;
        var grid=new Pen(Rule??Brushes.Gray,1);
        var line=new Pen(accent,1.7);
        for(int n=0;n<4;n++)
        {
            double y=8+n*(Bounds.Height-16)/3;
            context.DrawLine(grid,new(0,y),new(Bounds.Width,y));
        }
        Point? previous=null;
        for(int i=0;i<entries.Length;i++)
        {
            double x=entries.Length==1?Bounds.Width/2:8+i*(Bounds.Width-16)/(entries.Length-1);
            if(entries[i].Bytes is not long value){previous=null;continue;}
            double y=8+(Bounds.Height-16)*(hi-value)/(hi-lo);
            Point point=new(x,y);
            if(previous.HasValue)context.DrawLine(line,previous.Value,point);
            if(i==highlight || i==Selected)
            {
                context.DrawLine(grid,new(x,0),new(x,Bounds.Height));
                context.DrawEllipse(accent,null,point,i==Selected?5:4, i==Selected?5:4);
            }
            else if(entries.Length<48)context.DrawEllipse(accent,null,point,2.75,2.75);
            previous=point;
        }
    }
}
