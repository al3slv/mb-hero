using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

public readonly record struct TrendPoint(DateTime T, double V);

public sealed class TrendSeries : ObservableObject
{
    public TrendSeries(RegisterRow row, string block, Brush color)
    {
        Row = row; Block = block; Color = color;
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RegisterRow.Label) or nameof(RegisterRow.Unit) or nameof(RegisterRow.Title)) OnPropertyChanged(nameof(Name));
        };
    }
    public RegisterRow Row { get; }
    public string Block { get; }
    public Brush Color { get; }
    public string Name => $"{Row.Title}{(string.IsNullOrEmpty(Row.Unit) ? "" : $" [{Row.Unit}]")}";
    public List<TrendPoint> Points { get; } = new();
    public const int MaxPoints = 50000;
}

/// <summary>Gráfico de tendencia en tiempo real de los registros marcados "Tendencia".</summary>
public partial class TrendViewModel : ObservableObject
{
    private static readonly Brush[] Palette =
    {
        Freeze("#1F77B4"), Freeze("#D62728"), Freeze("#2CA02C"), Freeze("#FF7F0E"), Freeze("#9467BD"),
        Freeze("#8C564B"), Freeze("#E377C2"), Freeze("#17BECF"), Freeze("#BCBD22"), Freeze("#7F7F7F"),
    };
    private int _colorIndex;

    public TrendViewModel(MasterViewModel master)
    {
        master.BlockRefreshed += OnRefreshed;
        _window = Windows[1];
    }

    public ObservableCollection<TrendSeries> Series { get; } = new();
    public IReadOnlyList<Option<double>> Windows { get; } = new[]
    {
        new Option<double>(Loc.T("10 s"), 10), new Option<double>(Loc.T("1 min"), 60), new Option<double>(Loc.T("5 min"), 300),
        new Option<double>(Loc.T("15 min"), 900), new Option<double>(Loc.T("1 h"), 3600), new Option<double>(Loc.T("Todo"), 0),
    };

    [ObservableProperty] private bool _paused;
    /// <summary>Solo se registran puntos mientras la tendencia está iniciada (no consume recursos detenida).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RecordText)), NotifyPropertyChangedFor(nameof(Hint))] private bool _recording;
    public string RecordText => Recording ? Loc.T("■ Detener") : Loc.T("▶ Iniciar");
    public string Hint => Recording
        ? Loc.T("Registrando. Rueda: zoom · Arrastrar: desplazar · Doble clic: tiempo real")
        : Loc.T("Detenida. Marque registros con \"Tendencia\" en el Maestro, inicie un sondeo y presione Iniciar.");

    [RelayCommand]
    private void ToggleRecording() { Recording = !Recording; if (Recording) Paused = false; Version++; }
    [ObservableProperty] private Option<double> _window;
    [ObservableProperty] private bool _autoScaleY = true;
    [ObservableProperty] private double _yMin;
    [ObservableProperty] private double _yMax = 100;
    public int Version { get; private set; }

    private static Brush Freeze(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    private void OnRefreshed(ReadBlockViewModel block)
    {
        if (!Recording) return;
        var now = DateTime.Now;
        foreach (var s in Series.Where(s => !s.Row.InTrend).ToList()) Series.Remove(s);
        foreach (var row in block.Rows)
        {
            if (!row.InTrend || row.Numeric is not double v) continue;
            var s = Series.FirstOrDefault(x => ReferenceEquals(x.Row, row));
            if (s == null)
            {
                s = new TrendSeries(row, block.Name, Palette[_colorIndex++ % Palette.Length]);
                Series.Add(s);
            }
            s.Points.Add(new TrendPoint(now, v));
            if (s.Points.Count > TrendSeries.MaxPoints) s.Points.RemoveRange(0, s.Points.Count - TrendSeries.MaxPoints);
        }
        Version++;
    }

    [RelayCommand]
    private void Clear()
    {
        foreach (var s in Series) s.Points.Clear();
        Version++;
    }

    [RelayCommand]
    private void RemoveSeries(TrendSeries? s)
    {
        if (s == null) return;
        s.Row.InTrend = false;
        Series.Remove(s);
        Version++;
    }

    [RelayCommand]
    private void Export()
    {
        if (Series.Count == 0) return;
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"mbhero_tendencia_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dlg.ShowDialog() != true) return;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("Serie;Fecha;Hora;Valor\r\n");
        foreach (var s in Series)
            foreach (var p in s.Points)
                sb.Append($"\"{s.Name}\";{p.T:yyyy-MM-dd};{p.T:HH:mm:ss.fff};{p.V.ToString(inv)}\r\n");
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
    }
}
