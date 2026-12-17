using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Master;
using MbHero.Core.Profiles;
using MbHero.Core.Protocol;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

/// <summary>
/// Una ventana de lectura independiente (como en ModScan): función, rango y sondeo propios,
/// compartiendo la conexión del Maestro.
/// </summary>
public partial class ReadBlockViewModel : ObservableObject
{
    private readonly MasterViewModel _owner;
    private CancellationTokenSource? _pollCts;
    private bool _busy;

    public ReadBlockViewModel(MasterViewModel owner, string name)
    {
        _owner = owner;
        _name = name;
        _readFunction = Options.ReadFunctions[2];
        _format = Options.Formats[0];
        _wordOrder = Options.WordOrders[0];
    }

    public ObservableCollection<RegisterRow> Rows { get; } = new();
    public event Action<ReadBlockViewModel>? Refreshed;

    [ObservableProperty] private string _name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBitArea)), NotifyPropertyChangedFor(nameof(AreaPrefix))] private Option<FunctionCode> _readFunction;
    [ObservableProperty] private int _startAddress;
    [ObservableProperty] private int _quantity = 10;
    [ObservableProperty] private bool _oneBased;
    [ObservableProperty] private Option<DataFormat> _format;
    [ObservableProperty] private Option<WordOrder> _wordOrder;
    [ObservableProperty] private int _pollIntervalMs = 1000;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PollText))] private bool _isPolling;
    [ObservableProperty] private long _pollCount;
    [ObservableProperty] private string _lastRead = "";
    [ObservableProperty] private bool _showConfig;
    [ObservableProperty] private bool _showExtra = true;
    [ObservableProperty] private bool _showStats;
    [ObservableProperty] private bool _showBitView;
    public string PollText => IsPolling ? Loc.T("Detener") : Loc.T("Sondeo");
    public bool IsBitArea => ReadFunction.Value is FunctionCode.ReadCoils or FunctionCode.ReadDiscreteInputs;
    public string AreaPrefix => ReadFunction.Value switch
    {
        FunctionCode.ReadCoils => "0x",
        FunctionCode.ReadDiscreteInputs => "1x",
        FunctionCode.ReadInputRegisters => "3x",
        _ => "4x",
    };

    partial void OnFormatChanged(Option<DataFormat> value) => Reformat();
    partial void OnWordOrderChanged(Option<WordOrder> value) => Reformat();
    partial void OnOneBasedChanged(bool value) => Rows.Clear();
    partial void OnReadFunctionChanged(Option<FunctionCode> value) => Rows.Clear();
    partial void OnStartAddressChanged(int value) { if (!IsPolling) Rows.Clear(); }
    partial void OnQuantityChanged(int value) { if (!IsPolling) Rows.Clear(); }

    private int Offset => OneBased ? 1 : 0;

    [RelayCommand]
    public async Task ReadOnceAsync() => await ReadAsync();

    [RelayCommand]
    private void TogglePoll()
    {
        if (IsPolling) { StopPolling(); return; }
        if (!_owner.IsConnected) { _owner.SetStatus("Conecte primero.", true); return; }
        _pollCts = new CancellationTokenSource();
        IsPolling = true;
        _ = PollLoopAsync(_pollCts.Token);
    }

    public void StopPolling()
    {
        _pollCts?.Cancel();
        _pollCts = null;
        IsPolling = false;
    }

    [RelayCommand]
    private void ResetStats() { foreach (var r in Rows) r.ResetStats(); }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        PollCount = 0;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.Now;
            await _owner.EnsureConnectedAsync(ct);
            if (_owner.IsTransportOpen) await ReadAsync();
            PollCount++;
            var wait = PollIntervalMs - (int)(DateTime.Now - started).TotalMilliseconds;
            try { await Task.Delay(Math.Max(wait, 10), ct); } catch (OperationCanceledException) { break; }
        }
    }

    public async Task ReadAsync()
    {
        var master = _owner.Client;
        if (master == null) { _owner.SetStatus("Conecte primero.", true); return; }
        if (_busy) return;
        _busy = true;
        try
        {
            int start = StartAddress - Offset;
            if (start < 0 || start > 65535) throw new ArgumentOutOfRangeException(nameof(StartAddress), "Dirección inicial fuera de rango.");
            var qty = (ushort)Math.Clamp(Quantity, 1, 2000);
            byte unit = _owner.UnitId;
            switch (ReadFunction.Value)
            {
                case FunctionCode.ReadCoils: ShowBits(start, await master.ReadCoilsAsync(unit, (ushort)start, qty)); break;
                case FunctionCode.ReadDiscreteInputs: ShowBits(start, await master.ReadDiscreteInputsAsync(unit, (ushort)start, qty)); break;
                case FunctionCode.ReadHoldingRegisters: ShowRegisters(start, await master.ReadHoldingRegistersAsync(unit, (ushort)start, qty)); break;
                case FunctionCode.ReadInputRegisters: ShowRegisters(start, await master.ReadInputRegistersAsync(unit, (ushort)start, qty)); break;
            }
            LastRead = DateTime.Now.ToString("HH:mm:ss.fff");
            _owner.SetStatus($"{Name}: lectura OK ({master.Statistics.Snapshot().LastMs:F1} ms) - {DateTime.Now:HH:mm:ss}");
            Refreshed?.Invoke(this);
        }
        catch (Exception ex)
        {
            _owner.SetStatus($"{Name}: {ex.Message}", true);
            await _owner.OnReadErrorAsync(IsPolling);
        }
        finally { _busy = false; }
    }

    private void EnsureRows(int start, int count)
    {
        if (Rows.Count == count && Rows.Count > 0 && Rows[0].Address == start) return;
        var oldByAddr = Rows.ToDictionary(r => r.Address);
        Rows.Clear();
        for (int i = 0; i < count; i++)
        {
            var row = new RegisterRow(start + i, (start + i + Offset).ToString(), AreaPrefix)
            {
                ValueEdited = OnRowValueEdited,
                BitEdited = OnRowBitEdited,
                RegisterBitsEdited = OnRegisterBitsEdited,
                ReadOnlyBits = ReadFunction.Value != FunctionCode.ReadHoldingRegisters,
            };
            if (oldByAddr.TryGetValue(start + i, out var old)) CopyConfig(old, row);
            row.ConfigChanged += _ => Reformat();
            row.PanelChanged += r => _owner.OnPanelChanged(r);
            row.AlarmChanged += r => _owner.OnAlarmChanged(r);
            Rows.Add(row);
        }
    }

    private static void CopyConfig(RegisterRow from, RegisterRow to)
    {
        to.Label = from.Label; to.Unit = from.Unit; to.RowFormat = from.RowFormat;
        to.Scale = from.Scale; to.Offset = from.Offset; to.Decimals = from.Decimals;
        to.GaugeMin = from.GaugeMin; to.GaugeMax = from.GaugeMax; to.AlarmLow = from.AlarmLow; to.AlarmHigh = from.AlarmHigh;
        to.InTrend = from.InTrend; to.InPanel = from.InPanel;
    }

    private void ShowBits(int start, bool[] bits)
    {
        EnsureRows(start, bits.Length);
        for (int i = 0; i < bits.Length; i++)
        {
            var r = Rows[i];
            r.Suppress = true;
            r.Changed = r.Bit != bits[i];
            r.Bit = bits[i];
            r.Raw = (ushort)(bits[i] ? 1 : 0);
            r.Value = bits[i] ? "1 (ON)" : "0 (OFF)";
            r.Hex = bits[i] ? "1" : "0";
            r.Binary = r.Hex;
            r.Signed = r.Hex;
            r.Suppress = false;
            r.SetNumeric(bits[i] ? 1 : 0);
        }
    }

    private void ShowRegisters(int start, ushort[] regs)
    {
        EnsureRows(start, regs.Length);
        for (int i = 0; i < regs.Length; i++)
        {
            Rows[i].Changed = Rows[i].Raw != regs[i];
            Rows[i].Raw = regs[i];
        }
        Reformat();
    }

    /// <summary>Recalcula todas las columnas según formato de bloque/fila, escala y orden de palabras.</summary>
    public void Reformat()
    {
        if (IsBitArea) return;
        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < Rows.Count; i++)
        {
            var r = Rows[i];
            var fmt = r.RowFormat?.Value ?? Format.Value;
            bool is32 = DataConverter.Is32Bit(fmt);
            ushort next = i + 1 < Rows.Count ? Rows[i + 1].Raw : (ushort)0;
            r.Suppress = true;
            r.Hex = "0x" + r.Raw.ToString("X4");
            r.Binary = Convert.ToString(r.Raw, 2).PadLeft(16, '0').Insert(12, " ").Insert(8, " ").Insert(4, " ");
            r.Signed = ((short)r.Raw).ToString(inv);
            if (is32 && i + 1 >= Rows.Count)
            {
                r.Value = "(falta 2º registro)";
                r.Suppress = false;
                r.SetNumeric(null);
                continue;
            }
            double? numeric = fmt is DataFormat.Hex16 or DataFormat.Binary16 or DataFormat.Ascii && !r.HasScaling
                ? r.Raw
                : DataConverter.ToNumber(r.Raw, next, fmt, WordOrder.Value) * r.Scale + r.Offset;
            if (r.HasScaling && fmt is not (DataFormat.Hex16 or DataFormat.Binary16 or DataFormat.Ascii))
                r.Value = numeric!.Value.ToString(r.Decimals >= 0 ? "F" + r.Decimals : "G7", inv);
            else
                r.Value = DataConverter.Format(r.Raw, next, fmt, WordOrder.Value);
            r.Suppress = false;
            r.SetNumeric(numeric);
            r.UpdateBits();
            if (is32 && i + 1 < Rows.Count)
            {
                var low = Rows[++i];
                low.Suppress = true;
                low.Hex = "0x" + low.Raw.ToString("X4");
                low.Binary = Convert.ToString(low.Raw, 2).PadLeft(16, '0').Insert(12, " ").Insert(8, " ").Insert(4, " ");
                low.Signed = ((short)low.Raw).ToString(inv);
                low.Value = $"↑ ({r.DisplayAddress})";
                low.Suppress = false;
                low.UpdateBits();
            }
        }
    }

    private async void OnRowValueEdited(RegisterRow row, string text)
    {
        var master = _owner.Client;
        if (!_owner.EditInTable || IsBitArea || master == null) return;
        if (ReadFunction.Value != FunctionCode.ReadHoldingRegisters) { _owner.SetStatus("Solo los Holding Registers (4x) son escribibles.", true); return; }
        try
        {
            var fmt = row.RowFormat?.Value ?? Format.Value;
            ushort[] regs = row.HasScaling && fmt is not (DataFormat.Hex16 or DataFormat.Binary16 or DataFormat.Ascii)
                ? DataConverter.FromEngineering(double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture), row.Scale, row.Offset, fmt, WordOrder.Value)
                : DataConverter.Parse(text, fmt, WordOrder.Value);
            if (regs.Length == 1) await master.WriteSingleRegisterAsync(_owner.UnitId, (ushort)row.Address, regs[0]);
            else await master.WriteMultipleRegistersAsync(_owner.UnitId, (ushort)row.Address, regs);
            _owner.SetStatus($"Escrito {text} en {row.Title}.");
            if (!IsPolling) await ReadAsync();
        }
        catch (Exception ex) { _owner.SetStatus("Escritura fallida: " + ex.Message, true); if (!IsPolling) await ReadAsync(); }
    }

    private async void OnRowBitEdited(RegisterRow row, bool value)
    {
        var master = _owner.Client;
        if (!_owner.EditInTable || master == null) return;
        if (ReadFunction.Value != FunctionCode.ReadCoils) { _owner.SetStatus("Solo las Coils (0x) son escribibles.", true); return; }
        try
        {
            await master.WriteSingleCoilAsync(_owner.UnitId, (ushort)row.Address, value);
            _owner.SetStatus($"Coil {row.Title} = {(value ? "ON" : "OFF")}.");
            if (!IsPolling) await ReadAsync();
        }
        catch (Exception ex) { _owner.SetStatus("Escritura fallida: " + ex.Message, true); }
    }

    private async void OnRegisterBitsEdited(RegisterRow row, ushort value)
    {
        var master = _owner.Client;
        if (master == null || ReadFunction.Value != FunctionCode.ReadHoldingRegisters) { row.UpdateBits(); return; }
        try
        {
            await master.WriteSingleRegisterAsync(_owner.UnitId, (ushort)row.Address, value);
            _owner.SetStatus($"{row.Title} = 0x{value:X4}.");
            if (!IsPolling) await ReadAsync();
        }
        catch (Exception ex) { _owner.SetStatus("Escritura fallida: " + ex.Message, true); row.UpdateBits(); }
    }

    public FunctionCode Function => ReadFunction.Value;

    /// <summary>Crea las filas del rango actual (sin leer) para poder configurarlas o mostrar etiquetas.</summary>
    public void PrepareRows()
    {
        int start = StartAddress - Offset;
        if (start < 0 || start > 65535) return;
        EnsureRows(start, Math.Clamp(Quantity, 1, Math.Min(2000, 65536 - start)));
    }

    public BlockProfile ToProfile() => new()
    {
        Name = Name,
        Function = (int)ReadFunction.Value,
        Start = StartAddress,
        Quantity = Quantity,
        OneBased = OneBased,
        PollIntervalMs = PollIntervalMs,
        Format = Format.Value.ToString(),
        WordOrder = WordOrder.Value.ToString(),
        Rows = Rows.Where(r => r.Label.Length > 0 || r.Unit.Length > 0 || r.RowFormat != null || r.HasScaling || r.InTrend || r.InPanel || r.AlarmLow != null || r.AlarmHigh != null)
            .Select(r => new RowProfile
            {
                Address = r.Address,
                Label = r.Label.Length > 0 ? r.Label : null,
                Unit = r.Unit.Length > 0 ? r.Unit : null,
                Format = r.RowFormat?.Value.ToString(),
                Scale = r.Scale, Offset = r.Offset, Decimals = r.Decimals,
                Trend = r.InTrend, Panel = r.InPanel,
                GaugeMin = r.GaugeMin, GaugeMax = r.GaugeMax, AlarmLow = r.AlarmLow, AlarmHigh = r.AlarmHigh,
            }).ToList(),
    };

    public void ApplyProfile(BlockProfile p)
    {
        Name = p.Name;
        ReadFunction = Options.ReadFunctions.FirstOrDefault(o => (int)o.Value == p.Function) ?? Options.ReadFunctions[2];
        OneBased = p.OneBased;
        StartAddress = p.Start;
        Quantity = p.Quantity;
        PollIntervalMs = p.PollIntervalMs;
        if (Enum.TryParse<DataFormat>(p.Format, out var f)) Format = Options.Formats.First(o => o.Value == f);
        if (Enum.TryParse<WordOrder>(p.WordOrder, out var w)) WordOrder = Options.WordOrders.First(o => o.Value == w);
        // Filas: si el perfil define filas fuera del rango, se amplía
        if (p.Rows.Count > 0)
        {
            int minA = p.Rows.Min(r => r.Address), maxA = p.Rows.Max(r => r.Address);
            int start = StartAddress - Offset;
            if (minA < start || maxA >= start + Quantity)
            {
                StartAddress = Math.Min(minA, start) + Offset;
                Quantity = Math.Max(maxA, start + Quantity - 1) - (StartAddress - Offset) + 1;
            }
        }
        PrepareRows();
        foreach (var rp in p.Rows)
        {
            var r = Rows.FirstOrDefault(x => x.Address == rp.Address);
            if (r == null) continue;
            r.Label = rp.Label ?? "";
            r.Unit = rp.Unit ?? "";
            r.RowFormat = rp.Format != null && Enum.TryParse<DataFormat>(rp.Format, out var rf) ? Options.Formats.First(o => o.Value == rf) : null;
            r.Scale = rp.Scale == 0 ? 1 : rp.Scale;
            r.Offset = rp.Offset;
            r.Decimals = rp.Decimals;
            if (rp.GaugeMin is double gmin) r.GaugeMin = gmin;
            if (rp.GaugeMax is double gmax) r.GaugeMax = gmax;
            r.AlarmLow = rp.AlarmLow;
            r.AlarmHigh = rp.AlarmHigh;
            r.InTrend = rp.Trend;
            r.InPanel = rp.Panel;
        }
    }
}
