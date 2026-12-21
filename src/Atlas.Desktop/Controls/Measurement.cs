using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Atlas.Desktop.Controls;

/// <summary>The numeric template has separately focusable buttons and text editor.
/// Mirror the localized property name onto the focus target used by a screen reader.</summary>
public sealed class Measurement : NumericUpDown
{
    protected override Type StyleKeyOverride => typeof(NumericUpDown);
    public Measurement()
    {
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AutomationProperties.NameProperty && IsLoaded) LabelChildren();
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        // A hidden options flyout may only instantiate its template after the window has loaded.
        LabelChildren();
        return result;
    }
    void LabelChildren()
    {
        var label = AutomationProperties.GetName(this);
        if (string.IsNullOrWhiteSpace(label)) return;
        foreach (var child in this.GetVisualDescendants().OfType<Control>())
            switch (child.Name)
            {
                case "PART_IncreaseButton": AutomationProperties.SetName(child,label+" +"); break;
                case "PART_DecreaseButton": AutomationProperties.SetName(child,label+" −"); break;
                case "PART_TextBox": AutomationProperties.SetName(child,label); break;
            }
    }
}
