using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class EngineeringInspector : UserControl
{
    EngineeringPage? page;
    string last="";
    public EngineeringInspector()
    {
        InitializeComponent();
        AttachedToVisualTree+=(_,_)=>Bind(DataContext as EngineeringPage);
        DataContextChanged+=(_,_)=>Bind(DataContext as EngineeringPage);
        DetachedFromVisualTree+=(_,_)=>Bind(null);
    }
    void Bind(EngineeringPage? model)
    {
        if(page!=null)page.PropertyChanged-=Selected;
        page=model;last="";
        if(page!=null)page.PropertyChanged+=Selected;
    }
    void Selected(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(e.PropertyName!=nameof(EngineeringPage.InspectorTitle) || page==null)return;
        string key=page.InspectorTitle+"\n"+page.InspectorSubtitle;
        if(last!=key)DetailsScroll.Offset=default;
        last=key;
    }
}
