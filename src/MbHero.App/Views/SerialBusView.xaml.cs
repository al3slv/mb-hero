using System.Windows.Controls;
using System.Windows.Input;
using MbHero.App.ViewModels;

namespace MbHero.App.Views;

public partial class SerialBusView : UserControl
{
    public SerialBusView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SerialBusViewModel o) o.RowAdded -= ScrollTo;
            if (e.NewValue is SerialBusViewModel n) n.RowAdded += ScrollTo;
        };
    }

    private void ScrollTo(SniffRow row) => Grid.ScrollIntoView(row);

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SerialBusViewModel vm) vm.AnalyzeSelectedCommand.Execute(null);
    }
}
