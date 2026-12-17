using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.App.Localization;
using MbHero.App.Services;
using MbHero.Core.Profiles;

namespace MbHero.App.ViewModels;

/// <summary>Registro de datos a CSV: en cada lectura o cada N segundos, con inicio/fin programados y rotación diaria.</summary>
public partial class DataLoggerViewModel : ObservableObject
{
    private readonly MasterViewModel _master;
    private readonly DispatcherTimer _clock;
    private DataLogWriter? _writer;
    private DateTime _nextSample;
    private DateTime? _stopAt;

    public DataLoggerViewModel(MasterViewModel master, string? folder)
    {
        _master = master;
        _folder = folder ?? Path.Combine(AppSettings.BaseFolder, "Registros");
        _mode = Modes[0];
        master.BlockRefreshed += OnRefreshed;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
    }

    public IReadOnlyList<Option<bool>> Modes { get; } = new[]
    {
        new Option<bool>(Loc.T("En cada lectura"), false),
        new Option<bool>(Loc.T("Cada N segundos"), true),
    };

    [ObservableProperty] private string _folder;
    [ObservableProperty] private string _prefix = "mbhero";
    [ObservableProperty] private Option<bool> _mode;
    [ObservableProperty] private double _intervalSeconds = 1;
    [ObservableProperty] private bool _onlyLabeled;
    [ObservableProperty] private string _startAtText = "";
    [ObservableProperty] private string _stopAtText = "";
    [ObservableProperty] private int _durationMinutes;
    [ObservableProperty] private bool _startPolling = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText))] private bool _isLogging;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText))] private bool _isArmed;
    [ObservableProperty] private long _rows;
    [ObservableProperty] private string _currentFile = "";
    [ObservableProperty] private string _status = "Elija carpeta y modo. Los valores se registran con su escala y etiqueta.";
    public string StartText => IsLogging || IsArmed ? Loc.T("Detener registro") : Loc.T("Iniciar registro");

    [RelayCommand]
    private void Browse()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(Folder) ? Folder : AppSettings.BaseFolder };
        if (dlg.ShowDialog() == true) Folder = dlg.FolderName;
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try { Directory.CreateDirectory(Folder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Folder}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Status = ex.Message; }
    }

    [RelayCommand]
    private void Toggle()
    {
        if (IsLogging || IsArmed) { Stop("Registro detenido."); return; }
        if (TryParseTime(StartAtText, out var startAt) && startAt > DateTime.Now)
        {
            IsArmed = true;
            Status = $"Programado: comienza a las {startAt:HH:mm}.";
            return;
        }
        Start();
    }

    private void Start()
    {
        try
        {
            _writer = new DataLogWriter(Folder, string.IsNullOrWhiteSpace(Prefix) ? "mbhero" : Prefix.Trim());
            IsArmed = false;
            IsLogging = true;
            Rows = 0;
            _nextSample = DateTime.Now;
            _stopAt = TryParseTime(StopAtText, out var stop) ? stop : DurationMinutes > 0 ? DateTime.Now.AddMinutes(DurationMinutes) : null;
            if (StartPolling && _master.IsConnected)
                foreach (var b in _master.Blocks.Where(b => !b.IsPolling)) b.TogglePollCommand.Execute(null);
            Status = "Registrando" + (_stopAt is DateTime s ? $" hasta las {s:HH:mm:ss}." : ".") + (_master.IsConnected ? "" : " Atención: el Maestro no está conectado.");
        }
        catch (Exception ex) { Status = "No se pudo iniciar: " + ex.Message; }
    }

    private void Stop(string message)
    {
        _writer?.Dispose();
        _writer = null;
        IsLogging = false;
        IsArmed = false;
        Status = message;
    }

    private static bool TryParseTime(string text, out DateTime when)
    {
        when = default;
        if (!TimeSpan.TryParseExact(text.Trim(), new[] { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss" }, CultureInfo.InvariantCulture, out var ts)) return false;
        when = DateTime.Today + ts;
        return true;
    }

    private void Tick()
    {
        var now = DateTime.Now;
        if (IsArmed && TryParseTime(StartAtText, out var startAt) && now >= startAt) Start();
        if (!IsLogging) return;
        if (_stopAt is DateTime stop && now >= stop) { Stop($"Registro finalizado a las {now:HH:mm:ss} ({Rows} filas)."); return; }
        if (Mode.Value && now >= _nextSample)
        {
            WriteSnapshot(now);
            _nextSample = now.AddSeconds(Math.Max(0.1, IntervalSeconds));
        }
    }

    private void OnRefreshed(ReadBlockViewModel _)
    {
        if (IsLogging && !Mode.Value) WriteSnapshot(DateTime.Now);
    }

    private void WriteSnapshot(DateTime t)
    {
        if (_writer == null) return;
        var inv = CultureInfo.InvariantCulture;
        var values = new List<(string, string)>();
        foreach (var b in _master.Blocks)
            foreach (var r in b.Rows)
            {
                if (OnlyLabeled && r.Label.Length == 0) continue;
                if (r.Value.StartsWith('↑')) continue;
                var col = $"{b.Name}/{r.Title}{(r.Unit.Length > 0 ? $" [{r.Unit}]" : "")}";
                values.Add((col, r.Numeric is double n ? n.ToString("G10", inv) : r.Value));
            }
        if (values.Count == 0) return;
        try
        {
            _writer.Write(t, values);
            Rows = _writer.RowsWritten;
            CurrentFile = _writer.CurrentPath ?? "";
        }
        catch (Exception ex) { Stop("Error escribiendo el registro: " + ex.Message); }
    }
}
