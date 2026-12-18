using System.Windows.Controls;
using System.Windows.Input;

namespace MbHero.App.Views;

public partial class SlaveView : UserControl
{
    public SlaveView() => InitializeComponent();

    /// <summary>Ctrl+Enter: editar directamente el valor de la fila actual.</summary>
    private void MemoryGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        var item = MemoryGrid.CurrentItem ?? MemoryGrid.SelectedItem;
        if (item == null) return;
        MemoryGrid.CommitEdit();
        MemoryGrid.CurrentCell = new DataGridCellInfo(item, ValueColumn);
        MemoryGrid.BeginEdit();
        e.Handled = true;
    }

    private void ValueEditor_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is TextBox tb) { tb.Focus(); tb.SelectAll(); }
    }
}
