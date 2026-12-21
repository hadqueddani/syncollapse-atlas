using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class EvidenceList : UserControl
{
    public EvidenceList()=>InitializeComponent();
    void OpenRow(object? sender,TappedEventArgs e)
    {
        if(DataContext is EvidenceTable model && e.Source is Control c &&
            c.DataContext is EvidenceRow && model.Selection!=null)model.ActivateCommand.Execute(null);
    }
    void Keys(object? sender,KeyEventArgs e)
    {
        if(DataContext is not EvidenceTable table || table.Selection==null)return;
        if(e.Key==Key.Enter){table.ActivateCommand.Execute(null);e.Handled=true;}
        if(e.Key==Key.Space && table.Selection.Pickable && e.Source is not CheckBox)
        {table.Selection.Picked=!table.Selection.Picked;e.Handled=true;}
    }
}
