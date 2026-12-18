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
        // Enter en un cuadro de texto aplica el valor sin tener que salir del cuadro.
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.KeyDownEvent, new System.Windows.Input.KeyEventHandler((s, args) =>
        {
            if (args.Key != System.Windows.Input.Key.Enter || s is not TextBox tb || tb.AcceptsReturn) return;
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }));
        Settings = AppSettings.Load();
        Loc.Init(Settings.Language);
        try { ApplyTheme(Settings.Theme); } catch { /* si el tema falla se usa el clásico */ }
        base.OnStartup(e);
    }

    private void SetBrush(string key, string color) => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

    private void AddSetters(Type type, params (DependencyProperty Property, object Value)[] setters)
    {
        var baseStyle = Resources[type] as Style;
        var s = new Style(type, baseStyle);
        foreach (var (p, v) in setters) s.Setters.Add(new Setter(p, v));
        Resources[type] = s;
    }

    /// <summary>
    /// Clasico = controles de Windows. ClasicoGris = controles de Windows sobre fondo gris.
    /// Claro/Oscuro = tema Fluent de WPF. ClasicoOscuro = Fluent oscuro con tamaños compactos (los controles clásicos de Windows no tienen versión oscura).
    /// </summary>
    private void ApplyTheme(string theme)
    {
        if (theme == "ClasicoGris")
        {
            SetBrush("WindowBg", "#E6E6E6"); SetBrush("SurfaceBg", "#F0F0F0"); SetBrush("SubtleBg", "#E9E9E9");
            SetBrush("ChartBg", "#F5F5F5"); SetBrush("ChartGrid", "#D6D6D6");
            AddSetters(typeof(DataGrid),
                (Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0))),
                (DataGrid.RowBackgroundProperty, new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7))),
                (DataGrid.AlternatingRowBackgroundProperty, new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xEC))));
            Resources[typeof(TabControl)] = new Style(typeof(TabControl))
            {
                Setters = { new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE))) },
            };
            return;
        }
        if (theme is not ("Claro" or "Oscuro" or "ClasicoOscuro")) return;
        bool dark = theme != "Claro";
#pragma warning disable WPF0001
        ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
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
        if (theme == "ClasicoOscuro")
        {
            // Compacto: alturas y márgenes parecidos al estilo clásico.
            AddSetters(typeof(Button), (FrameworkElement.MinHeightProperty, 24.0), (Control.PaddingProperty, new Thickness(8, 2, 8, 2)));
            AddSetters(typeof(TextBox), (FrameworkElement.MinHeightProperty, 24.0), (Control.PaddingProperty, new Thickness(4, 1, 4, 1)));
            AddSetters(typeof(ComboBox), (FrameworkElement.MinHeightProperty, 24.0), (Control.PaddingProperty, new Thickness(6, 1, 6, 1)));
            AddSetters(typeof(CheckBox), (FrameworkElement.MinHeightProperty, 20.0));
            AddSetters(typeof(DataGrid), (DataGrid.MinRowHeightProperty, 22.0));
        }
        var accent = TryFindResource("AccentButtonStyle") as Style ?? (Style)Resources[typeof(Button)];
        var primary = new Style(typeof(Button), accent);
        primary.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        primary.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(2)));
        if (theme == "ClasicoOscuro") primary.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 24.0));
        Resources["PrimaryButton"] = primary;

        if (dark)
        {
            SetBrush("TextFg", "#E6E6E6"); SetBrush("MutedFg", "#A0A0A0"); SetBrush("SubtleBg", "#2B2B2B"); SetBrush("SurfaceBg", "#252526");
            SetBrush("TxFg", "#8AB4F8"); SetBrush("RxFg", "#81C995"); SetBrush("ChartBg", "#1E1E1E"); SetBrush("ChartGrid", "#3A3A3A"); SetBrush("ChartText", "#BDBDBD");
        }
    }
}
