using System.Windows.Controls;
using System.Windows.Input;
using MbHero.App.ViewModels;

namespace MbHero.App.Views;

public partial class ScannerView : UserControl
{
    public ScannerView() => InitializeComponent();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ScannerViewModel vm) vm.SendToMasterCommand.Execute(null);
    }
}
