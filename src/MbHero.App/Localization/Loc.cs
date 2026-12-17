using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace MbHero.App.Localization;

/// <summary>
/// Traducción de la interfaz. Los textos se escriben en español; en inglés se reemplazan al cargarse cada control.
/// Los mensajes de diagnóstico se mantienen en español.
/// </summary>
public static class Loc
{
    public static string Language { get; private set; } = "es";
    private static Dictionary<string, string>? _map;

    public static void Init(string language)
    {
        Language = language == "en" ? "en" : "es";
        _map = Language == "en" ? StringsEn.Map : null;
        if (_map == null) return;
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Translate(s as DependencyObject)));
        EventManager.RegisterClassHandler(typeof(FrameworkContentElement), FrameworkContentElement.LoadedEvent, new RoutedEventHandler((s, _) => Translate(s as DependencyObject)));
    }

    /// <summary>Traduce un texto (para ViewModels).</summary>
    public static string T(string spanish) => _map != null && _map.TryGetValue(spanish, out var en) ? en : spanish;

    private static void Translate(DependencyObject? d)
    {
        if (d == null || _map == null) return;
        TranslateProp(d, ContentControl.ContentProperty);
        TranslateProp(d, HeaderedContentControl.HeaderProperty);
        TranslateProp(d, HeaderedItemsControl.HeaderProperty);
        TranslateProp(d, TextBlock.TextProperty);
        TranslateProp(d, FrameworkElement.ToolTipProperty);
        if (d is TextBlock tb)
            foreach (var run in tb.Inlines.OfType<Run>()) TranslateProp(run, Run.TextProperty);
        if (d is DataGrid dg)
            foreach (var c in dg.Columns)
                if (c.Header is string h) c.Header = T(h);
    }

    private static void TranslateProp(DependencyObject d, DependencyProperty p)
    {
        if (d.ReadLocalValue(p) is string s && s.Length > 0)
        {
            var t = T(s.Trim());
            if (!ReferenceEquals(t, s.Trim())) d.SetValue(p, s.Replace(s.Trim(), t));
        }
    }
}
