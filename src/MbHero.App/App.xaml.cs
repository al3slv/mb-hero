using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MbHero.App.Localization;
using MbHero.App.Services;

namespace MbHero.App;

public partial class App : Application
{
    public AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "MB-Hero - error inesperado", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        Settings = AppSettings.Load();
        Loc.Init(Settings.Language);
        try { ApplyTheme(Settings.Theme); } catch { /* si el tema falla se usa el clásico */ }
        base.OnStartup(e);
    }

    /// <summary>
    /// Clasico = estilo actual de Windows. Claro/Oscuro = tema Fluent de WPF (.NET 10), manteniendo los ajustes de márgenes propios.
    /// </summary>
    private void ApplyTheme(string theme)
    {
        if (theme is not ("Claro" or "Oscuro")) return;
#pragma warning disable WPF0001
        ThemeMode = theme == "Oscuro" ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        // Reconstruir los estilos propios sobre los estilos Fluent para no perder sus plantillas.
        foreach (var type in new[] { typeof(GroupBox), typeof(Label), typeof(TextBox), typeof(ComboBox), typeof(Button), typeof(CheckBox), typeof(DataGrid) })
        {
            if (Resources[type] is not Style mine) continue;
            Resources.Remove(type);
            var fluent = TryFindResource(type) as Style;
            var s = new Style(type, fluent);
            foreach (var setter in mine.Setters.OfType<Setter>())
                if (setter.Property != Control.PaddingProperty || type != typeof(Button)) s.Setters.Add(new Setter(setter.Property, setter.Value));
            Resources[type] = s;
        }
        var accent = TryFindResource("AccentButtonStyle") as Style ?? (Style)Resources[typeof(Button)];
        var primary = new Style(typeof(Button), accent);
        primary.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        primary.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(2)));
        Resources["PrimaryButton"] = primary;

        if (theme == "Oscuro")
        {
            void Set(string key, string color) => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            Set("TextFg", "#E6E6E6"); Set("MutedFg", "#A0A0A0"); Set("SubtleBg", "#2B2B2B"); Set("SurfaceBg", "#252526");
            Set("TxFg", "#8AB4F8"); Set("RxFg", "#81C995"); Set("ChartBg", "#1E1E1E"); Set("ChartGrid", "#3A3A3A"); Set("ChartText", "#BDBDBD");
        }
    }
}
