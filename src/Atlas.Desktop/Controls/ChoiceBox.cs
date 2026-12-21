using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;

namespace Atlas.Desktop.Controls;

/// <summary>Keep the model selection across a replace of the asynchronously loaded choices.</summary>
public sealed class ChoiceBox : ComboBox
{
    protected override Type StyleKeyOverride=>typeof(ComboBox);
    public ChoiceBox()
    {
        HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
        ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<object>((value,_)=>
        {
            var label=new TextBlock
            {
                Text=value?.ToString(),TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis,
                VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center
            };
            ToolTip.SetTip(label,label.Text);
            return label;
        });
    }
    public static readonly StyledProperty<object?> PickedProperty=AvaloniaProperty.Register<ChoiceBox,object?>(
        nameof(Picked),defaultBindingMode:BindingMode.TwoWay);
    public object? Picked {get=>GetValue(PickedProperty);set=>SetValue(PickedProperty,value);}
    bool scheduled;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==PickedProperty || change.Property==ItemsSourceProperty)
        {
            // Avalonia can clear SelectedItem after ItemsSource is replaced, even for equal records.
            if(scheduled)return;
            scheduled=true;
            Dispatcher.UIThread.Post(()=>
            {
                scheduled=false;
                if(!Equals(SelectedItem,Picked))SetCurrentValue(SelectedItemProperty,Picked);
            });
        }
        if(change.Property==SelectedItemProperty && SelectedItem is {} value && !Equals(value,Picked))
            SetCurrentValue(PickedProperty,value);
    }
}
