using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Slave;
using Microsoft.Win32;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

public sealed class MapRangeRow
{
    public MapRangeRow(MapRange r, int offset) { Range = r; Offset = offset; }
    public MapRange Range { get; }
    private int Offset { get; }
    public string Area => Options.Areas.First(a => a.Value == Range.Area).Label;
    public int From => Range.Start + Offset;
    public int To => Range.End + Offset;
    public int Count => Range.Count;
    public MapStatus Status => Range.Status;
    public string StatusText => Range.Status switch
    {
        MapStatus.Valid => "VÁLIDO",
        MapStatus.IllegalAddress => "Bache (exc. 02)",
        MapStatus.OtherException => "Excepción",
        MapStatus.NoResponse => "Sin respuesta",
        _ => "Error",
    };
    public string Detail => Range.Detail;
}

/// <summary>Escáner automático del mapa de registros del esclavo conectado en el Maestro.</summary>
public partial class ScannerViewModel : ObservableObject
{
    private readonly MasterViewModel _masterVm;
    private readonly Action _showMaster;
    private CancellationTokenSource? _cts;
    private RegisterMapScanner? _last;
    private readonly List<MapRange> _results = new();

    public ScannerViewModel(MasterViewModel masterVm, Action showMaster)
    {
        _masterVm = masterVm;
        _showMaster = showMaster;
    }

    public ObservableCollection<MapRangeRow> Rows { get; } = new();

    [ObservableProperty] private bool _scanCoils;
    [ObservableProperty] private bool _scanDiscrete;
    [ObservableProperty] private bool _scanInput;
    [ObservableProperty] private bool _scanHolding = true;
    [ObservableProperty] private int _start;
    [ObservableProperty] private int _end = 9999;
    [ObservableProperty] private bool _oneBased;
    [ObservableProperty] private int _blockSize = 100;
    [ObservableProperty] private int _resolution = 1;
    [ObservableProperty] private int _delayMs = 20;
    [ObservableProperty] private int _maxTimeouts = 30;
    [ObservableProperty] private bool _splitOnOther = true;
    [ObservableProperty] private bool _splitOnTimeout = true;
    [ObservableProperty] private bool _onlyValid;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScanText))] private bool _isScanning;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _status = "Conecte en la pestaña Maestro y elija las áreas a escanear.";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private MapRangeRow? _selected;
    public string ScanText => IsScanning ? Loc.T("Cancelar") : Loc.T("Escanear mapa");

    partial void OnOnlyValidChanged(bool value) => RebuildRows();
    partial void OnOneBasedChanged(bool value) => RebuildRows();

    private int Offset => OneBased ? 1 : 0;

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsScanning) { _cts?.Cancel(); return; }
        var master = _masterVm.Client;
        if (master == null || !_masterVm.IsConnected) { Status = "Primero conecte al esclavo en la pestaña Maestro."; return; }
        var areas = new List<DataArea>();
        if (ScanCoils) areas.Add(DataArea.Coils);
        if (ScanDiscrete) areas.Add(DataArea.DiscreteInputs);
        if (ScanInput) areas.Add(DataArea.InputRegisters);
        if (ScanHolding) areas.Add(DataArea.HoldingRegisters);
        if (areas.Count == 0) { Status = "Seleccione al menos un área."; return; }

        var opts = new MapScanOptions
        {
            Start = Math.Clamp(Start - Offset, 0, 65535),
            End = Math.Clamp(End - Offset, 0, 65535),
            BlockSize = BlockSize,
            Resolution = Math.Max(1, Resolution),
            DelayMs = Math.Max(0, DelayMs),
            MaxConsecutiveTimeouts = Math.Max(0, MaxTimeouts),
            SplitOnOtherExceptions = SplitOnOther,
            SplitOnTimeout = SplitOnTimeout,
        };
        if (opts.End < opts.Start) { Status = "El rango es inválido (hasta < desde)."; return; }

        _results.Clear();
        Rows.Clear();
        Summary = "";
        IsScanning = true;
        _cts = new CancellationTokenSource();
        var scanner = new RegisterMapScanner(master, _masterVm.UnitId, opts);
        _last = scanner;
        var started = DateTime.Now;
        try
        {
            for (int i = 0; i < areas.Count; i++)
            {
                int idx = i;
                var prog = new Progress<ScanProgress>(p =>
                {
                    Progress = 100.0 * (idx + (p.Total == 0 ? 0 : (double)p.Done / p.Total)) / areas.Count;
                    Status = $"{AreaLabel(p.Area)}: {p.Done}/{p.Total} direcciones, consultando {p.CurrentStart + Offset} (x{p.CurrentCount}). Peticiones: {p.Requests}";
                });
                var ranges = await scanner.ScanAsync(areas[i], prog, _cts.Token);
                _results.AddRange(ranges);
                RebuildRows();
            }
            Progress = 100;
            Status = $"Escaneo completo en {(DateTime.Now - started).TotalSeconds:F1} s con {scanner.Requests} peticiones.";
        }
        catch (OperationCanceledException) { Status = "Escaneo cancelado. Se muestran los resultados parciales."; }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            IsScanning = false;
            RebuildRows();
            BuildSummary();
        }
    }

    private void RebuildRows()
    {
        Rows.Clear();
        foreach (var r in _results.Where(r => !OnlyValid || r.Status == MapStatus.Valid))
            Rows.Add(new MapRangeRow(r, Offset));
    }

    private void BuildSummary()
    {
        var sb = new StringBuilder();
        foreach (var g in _results.GroupBy(r => r.Area))
        {
            var valid = g.Where(r => r.Status == MapStatus.Valid).ToList();
            var gaps = g.Where(r => r.Status != MapStatus.Valid).Sum(r => r.Count);
            sb.Append($"{AreaLabel(g.Key)}: {valid.Sum(r => r.Count)} direcciones válidas en {valid.Count} bloque(s), {gaps} sin dato. ");
            if (valid.Count > 0)
                sb.Append("Bloques: " + string.Join(", ", valid.Take(12).Select(r => r.Start == r.End ? $"{r.Start + Offset}" : $"{r.Start + Offset}-{r.End + Offset}")) + (valid.Count > 12 ? ", ..." : ""));
            sb.AppendLine();
        }
        Summary = sb.ToString().TrimEnd();
    }

    [RelayCommand]
    private async Task SendToMasterAsync()
    {
        if (Selected is not { Status: MapStatus.Valid } row) { Status = "Seleccione un rango VÁLIDO para leerlo en el Maestro."; return; }
        var fc = row.Range.Area switch
        {
            DataArea.Coils => FunctionCode.ReadCoils,
            DataArea.DiscreteInputs => FunctionCode.ReadDiscreteInputs,
            DataArea.InputRegisters => FunctionCode.ReadInputRegisters,
            _ => FunctionCode.ReadHoldingRegisters,
        };
        _showMaster();
        await _masterVm.LoadReadAsync(fc, row.Range.Start, row.Range.Count, OneBased);
    }

    [RelayCommand]
    private void Export()
    {
        if (_results.Count == 0) { Status = "No hay resultados para exportar."; return; }
        var dlg = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"mbhero_mapa_{_masterVm.ConnectionLabel.Replace(' ', '_')}_uid{_masterVm.UnitId}_{DateTime.Now:yyyyMMdd_HHmmss}.csv".Replace(':', '_'),
        };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder();
        sb.Append($"MB-Hero - Mapa Modbus;{_masterVm.ConnectionLabel};Unit ID {_masterVm.UnitId};{DateTime.Now:yyyy-MM-dd HH:mm:ss};Base {(OneBased ? 1 : 0)}\r\n\r\n");
        sb.Append("RANGOS\r\nÁrea;Desde;Hasta;Cantidad;Estado;Detalle\r\n");
        foreach (var r in _results.Select(x => new MapRangeRow(x, Offset)))
            sb.Append($"{r.Area};{r.From};{r.To};{r.Count};{r.StatusText};\"{r.Detail.Replace("\"", "\"\"")}\"\r\n");
        if (_last != null)
        {
            sb.Append("\r\nVALORES\r\nÁrea;Dirección;Valor;Hex\r\n");
            foreach (var (area, vals) in _last.Values)
                foreach (var (addr, v) in vals)
                    sb.Append($"{AreaLabel(area)};{addr + Offset};{v};0x{v:X4}\r\n");
        }
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        Status = "Mapa exportado: " + dlg.FileName;
    }

    private static string AreaLabel(DataArea a) => Options.Areas.First(o => o.Value == a).Label;
}
