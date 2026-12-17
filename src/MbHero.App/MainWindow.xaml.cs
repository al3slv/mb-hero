using System.Windows;
using MbHero.App.ViewModels;

namespace MbHero.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
