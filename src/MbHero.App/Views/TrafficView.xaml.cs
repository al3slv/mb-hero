using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MbHero.App.ViewModels;

namespace MbHero.App.Views;

public partial class TrafficView : UserControl
{
    public TrafficView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is TrafficViewModel o) o.RowAdded -= ScrollTo;
            if (e.NewValue is TrafficViewModel n) n.RowAdded += ScrollTo;
        };
    }

    private void ScrollTo(TrafficRow row) => Grid.ScrollIntoView(row);

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is TrafficViewModel vm) vm.AnalyzeSelectedCommand.Execute(null);
    }
}
