using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using Microsoft.Win32;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

public sealed class SniffRow
{
    public SniffRow(SniffedFrame f) => F = f;
    public SniffedFrame F { get; }
    public string Time => F.Timestamp.ToString("HH:mm:ss.fff");
    public string Gap => F.GapMs > 0 ? F.GapMs.ToString("F1") : "";
    public string Address => F.Data.Length > 0 ? F.Data[0].ToString() : "";
    public string Hex => Core.Protocol.Hex.ToHex(F.Data);
    public string Summary => F.Summary;
    public bool CrcOk => F.CrcOk;
    public bool IsResponse => F.Role == FrameRole.Response;
}

public sealed record DetectRow(string Settings, string Detail, bool Echo, DetectResult Result);

/// <summary>Pestaña Bus serie: monitor pasivo (sniffer) RS-485 y autodetección de parámetros.</summary>
public partial class SerialBusViewModel : ObservableObject
{
    private readonly MasterViewModel _masterVm;
    private readonly Action _showMaster;
    private readonly ConcurrentQueue<SniffedFrame> _pending = new();
    private RtuSniffer? _sniffer;
    private CancellationTokenSource? _detectCts;

    public SerialBusViewModel(MasterViewModel masterVm, Action showMaster)
    {
        _masterVm = masterVm;
        _showMaster = showMaster;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        t.Tick += (_, _) => Flush();
        t.Start();
    }

    public SerialSettingsViewModel Serial { get; } = new();
    public ObservableCollection<SniffRow> Rows { get; } = new();
    public event Action<string>? AnalyzeRequested;
    public event Action<SniffRow>? RowAdded;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SniffText))] private bool _isSniffing;
    [ObservableProperty] private string _sniffStatus = "Conecte el conversor en paralelo al bus RS-485 (solo escucha, no transmite).";
    [ObservableProperty] private long _framesOk;
    [ObservableProperty] private long _framesBad;
    [ObservableProperty] private bool _autoScroll = true;
    [ObservableProperty] private SniffRow? _selected;
    public string SniffText => IsSniffing ? Loc.T("Detener") : Loc.T("Escuchar bus");

    [RelayCommand]
    private async Task ToggleSniffAsync()
    {
        if (IsSniffing)
        {
            await _sniffer!.StopAsync();
            _sniffer = null;
            IsSniffing = false;
            SniffStatus = "Detenido.";
            return;
        }
        try
        {
            var st = Serial.ToSettings();
            var sn = new RtuSniffer(new SerialChannel(st)) { EndOfFrameSilenceMs = Serial.SilenceMs };
            sn.FrameCaptured += f => _pending.Enqueue(f);
            await sn.StartAsync();
            _sniffer = sn;
            IsSniffing = true;
            SniffStatus = $"Escuchando {st.Describe()}... Si solo aparecen errores de CRC, los baudios/paridad no coinciden con el bus.";
        }
        catch (Exception ex) { SniffStatus = ex.Message; }
    }

    private void Flush()
    {
        SniffRow? last = null;
        while (_pending.TryDequeue(out var f))
        {
            last = new SniffRow(f);
            Rows.Add(last);
            if (Rows.Count > 5000) Rows.RemoveAt(0);
        }
        if (_sniffer != null) { FramesOk = _sniffer.FramesOk; FramesBad = _sniffer.FramesBad; }
        if (last != null && AutoScroll) RowAdded?.Invoke(last);
    }

    [RelayCommand]
    private void ClearSniff() { Rows.Clear(); }

    [RelayCommand]
    private void AnalyzeSelected() { if (Selected != null) AnalyzeRequested?.Invoke(Selected.Hex); }

    [RelayCommand]
    private void ExportSniff()
    {
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"mbhero_bus_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("Hora;Silencio previo ms;Dirección;CRC;Trama;Detalle\r\n");
        foreach (var r in Rows) sb.Append($"{r.Time};{r.Gap};{r.Address};{(r.CrcOk ? "OK" : "ERROR")};{r.Hex};\"{r.Summary.Replace("\"", "\"\"")}\"\r\n");
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
    }

    // Autodetección
    [ObservableProperty] private int _detectUnitId = 1;
    [ObservableProperty] private int _detectAddress;
    [ObservableProperty] private int _detectTimeoutMs = 300;
    [ObservableProperty] private bool _tryNone = true;
    [ObservableProperty] private bool _tryEven = true;
    [ObservableProperty] private bool _tryOdd;
    [ObservableProperty] private bool _tryTwoStop;
    [ObservableProperty] private bool _stopAtFirst = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DetectText))] private bool _isDetecting;
    [ObservableProperty] private double _detectProgress;
    [ObservableProperty] private string _detectStatus = "";
    [ObservableProperty] private DetectRow? _selectedDetect;
    public string DetectText => IsDetecting ? Loc.T("Cancelar") : Loc.T("Autodetectar");
    public ObservableCollection<DetectRow> DetectResults { get; } = new();

    [RelayCommand]
    private async Task DetectAsync()
    {
        if (IsDetecting) { _detectCts?.Cancel(); return; }
        if (IsSniffing) { DetectStatus = "Detenga el sniffer primero (usa el mismo puerto)."; return; }
        var parities = new List<Parity>();
        if (TryNone) parities.Add(Parity.None);
        if (TryEven) parities.Add(Parity.Even);
        if (TryOdd) parities.Add(Parity.Odd);
        if (parities.Count == 0) { DetectStatus = "Elija al menos una paridad."; return; }
        DetectResults.Clear();
        IsDetecting = true;
        _detectCts = new CancellationTokenSource();
        try
        {
            var prog = new Progress<DetectProgress>(p =>
            {
                DetectProgress = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
                DetectStatus = p.Current.Length > 0 ? $"Probando {p.Current} ({p.Done + 1}/{p.Total})" : "";
            });
            var found = await SerialTools.DetectAsync(Serial.ToSettings(), (byte)DetectUnitId, (ushort)DetectAddress,
                SerialTools.CommonBaudRates, parities, TryTwoStop, DetectTimeoutMs, StopAtFirst, prog, _detectCts.Token);
            foreach (var r in found)
                DetectResults.Add(new DetectRow($"{r.BaudRate} 8{r.Parity.ToString()[0]}{(r.StopBits == StopBits.Two ? 2 : 1)}", r.Detail, r.EchoDetected, r));
            DetectStatus = found.Count == 0
                ? "Ninguna combinación respondió. Revisar: dirección del esclavo, cableado A/B (probar invertir), alimentación, RTS del conversor, o que el equipo no use 7 bits de datos."
                : $"Encontrado: {DetectResults[0].Settings}{(found[0].EchoDetected ? " (con eco local)" : "")}. Use 'Aplicar al Maestro'.";
            SelectedDetect = DetectResults.FirstOrDefault();
        }
        catch (OperationCanceledException) { DetectStatus = "Cancelado."; }
        catch (Exception ex) { DetectStatus = ex.Message; }
        finally { IsDetecting = false; DetectProgress = 0; }
    }

    [RelayCommand]
    private void ApplyToMaster()
    {
        if (SelectedDetect == null) return;
        var r = SelectedDetect.Result;
        _masterVm.Serial.CopyPortFrom(Serial);
        _masterVm.Serial.Apply(r.BaudRate, r.Parity, r.StopBits, r.EchoDetected);
        _masterVm.Kind = SerialOptions.MasterKinds.First(k => k.Value == ConnectionKind.Rtu);
        _masterVm.UnitId = r.UnitId;
        _showMaster();
    }
}
