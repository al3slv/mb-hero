using System.ComponentModel;
using System.Windows;
using MbHero.App.ViewModels;

namespace MbHero.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        if (TryFindResource("WindowBg") is System.Windows.Media.Brush bg) Background = bg;
        DataContext = new MainViewModel();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.OnClosing();
    }
}
