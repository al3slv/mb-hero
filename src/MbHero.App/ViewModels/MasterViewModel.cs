using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using MbHero.Core.Transport;

namespace MbHero.App.ViewModels;

/// <summary>Maestro Modbus TCP: conexión, lectura/escritura, sondeo cíclico.</summary>
public partial class MasterViewModel : ObservableObject
{
    private readonly TrafficMonitor _monitor;
    private readonly CommStatistics _stats = new();
    private IModbusTransport? _transport;
    private ModbusMaster? _master;
    private CancellationTokenSource? _pollCts;
    private bool _busy;

    public MasterViewModel(TrafficMonitor monitor)
    {
        _monitor = monitor;
        _readFunction = Options.ReadFunctions[2];
        _writeFunction = Options.WriteFunctions[1];
        _format = Options.Formats[0];
        _wordOrder = Options.WordOrders[0];
        _kind = SerialOptions.MasterKinds[0];
    }

    public SerialSettingsViewModel Serial { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSerial)), NotifyPropertyChangedFor(nameof(IsNetwork))]
    private Option<ConnectionKind> _kind;
    public bool IsSerial => Kind.Value == ConnectionKind.Rtu;
    public bool IsNetwork => !IsSerial;
    public IModbusTransport? Transport => _transport;
    public string ConnectionLabel => IsSerial ? Serial.ToSettings().Describe() : $"{Host}:{Port}";

    partial void OnKindChanged(Option<ConnectionKind> value)
    {
        if (value.Value == ConnectionKind.RtuOverTcp && Port == 502) Port = 4001;
        if (value.Value == ConnectionKind.Tcp && Port == 4001) Port = 502;
    }


    public StatsViewModel Stats { get; } = new();
    public CommStatistics Statistics => _stats;
    public ObservableCollection<RegisterRow> Rows { get; } = new();

    // Conexión
    [ObservableProperty] private string _host = "127.0.0.1";
    [ObservableProperty] private int _port = 502;
    [ObservableProperty] private byte _unitId = 1;
    [ObservableProperty] private int _timeoutMs = 1000;
    [ObservableProperty] private int _retries;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConnectText))] private bool _isConnected;
    public string ConnectText => IsConnected ? "Desconectar" : "Conectar";

    // Lectura
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBitArea))] private Option<FunctionCode> _readFunction;
    [ObservableProperty] private int _startAddress;
    [ObservableProperty] private int _quantity = 10;
    [ObservableProperty] private bool _oneBased;
    [ObservableProperty] private Option<DataFormat> _format;
    [ObservableProperty] private Option<WordOrder> _wordOrder;
    [ObservableProperty] private int _pollIntervalMs = 1000;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PollText))] private bool _isPolling;
    [ObservableProperty] private bool _editInTable = true;
    public string PollText => IsPolling ? "Detener sondeo" : "Sondeo cíclico";
    public bool IsBitArea => ReadFunction.Value is FunctionCode.ReadCoils or FunctionCode.ReadDiscreteInputs;

    // Escritura
    [ObservableProperty] private Option<FunctionCode> _writeFunction;
    [ObservableProperty] private int _writeAddress;
    [ObservableProperty] private string _writeValues = "0";

    // Estado
    [ObservableProperty] private string _status = "Desconectado. Ingrese IP/puerto y presione Conectar.";
    [ObservableProperty] private bool _statusIsError;
    [ObservableProperty] private long _pollCount;

    partial void OnFormatChanged(Option<DataFormat> value) => Reformat();
    partial void OnWordOrderChanged(Option<WordOrder> value) => Reformat();
    partial void OnOneBasedChanged(bool value) => Rows.Clear();
    partial void OnReadFunctionChanged(Option<FunctionCode> value) => Rows.Clear();

    private int Offset => OneBased ? 1 : 0;

    [RelayCommand]
    private async Task ToggleConnectAsync()
    {
        if (IsConnected) { await DisconnectAsync(); return; }
        try
        {
            _transport = CreateTransport();
            SetStatus($"Conectando a {ConnectionLabel}...");
            await _transport.ConnectAsync();
            _master = new ModbusMaster(_transport, _stats) { Retries = Retries };
            IsConnected = true;
            SetStatus($"Conectado a {ConnectionLabel}." + (IsSerial ? " Presione Leer: el puerto COM no confirma que haya equipos hasta la primera respuesta." : ""));
        }
        catch (Exception ex)
        {
            _transport = null;
            SetStatus(ex.Message, true);
        }
    }

    private IModbusTransport CreateTransport()
    {
        switch (Kind.Value)
        {
            case ConnectionKind.Rtu:
            {
                var st = Serial.ToSettings();
                return new RtuTransport(new SerialChannel(st), _monitor)
                {
                    TimeoutMs = TimeoutMs, Echo = st.Echo,
                    InterFrameMs = Serial.InterFrameMs, EndOfFrameSilenceMs = Serial.SilenceMs,
                };
            }
            case ConnectionKind.RtuOverTcp:
                return new RtuTransport(new TcpByteChannel(Host.Trim(), Port), _monitor)
                {
                    TimeoutMs = TimeoutMs, Echo = EchoMode.Off, EndOfFrameSilenceMs = Serial.SilenceMs,
                };
            default:
                return new TcpTransport(Host.Trim(), Port, _monitor) { TimeoutMs = TimeoutMs };
        }
    }

    private async Task DisconnectAsync()
    {
        StopPolling();
        if (_transport != null) await _transport.DisposeAsync();
        _transport = null; _master = null;
        IsConnected = false;
        SetStatus("Desconectado.");
    }

    partial void OnTimeoutMsChanged(int value) { if (_transport != null) _transport.TimeoutMs = value; }
    partial void OnRetriesChanged(int value) { if (_master != null) _master.Retries = value; }

    [RelayCommand]
    private async Task ReadOnceAsync() => await ReadAsync();

    [RelayCommand]
    private void TogglePoll()
    {
        if (IsPolling) { StopPolling(); return; }
        if (!IsConnected) { SetStatus("Conecte primero.", true); return; }
        _pollCts = new CancellationTokenSource();
        IsPolling = true;
        _ = PollLoopAsync(_pollCts.Token);
    }

    private void StopPolling()
    {
        _pollCts?.Cancel();
        _pollCts = null;
        IsPolling = false;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        PollCount = 0;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.Now;
            if (_transport is { IsConnected: false })
            {
                try { await _transport.ConnectAsync(ct); SetStatus("Reconectado."); }
                catch (Exception ex) when (ex is not OperationCanceledException) { SetStatus("Reconexión fallida: " + ex.Message, true); }
            }
            else await ReadAsync();
            PollCount++;
            var wait = PollIntervalMs - (int)(DateTime.Now - started).TotalMilliseconds;
            try { await Task.Delay(Math.Max(wait, 10), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReadAsync()
    {
        if (_master == null) { SetStatus("Conecte primero.", true); return; }
        if (_busy) return;
        _busy = true;
        try
        {
            int start = StartAddress - Offset;
            if (start < 0 || start > 65535) throw new ArgumentOutOfRangeException(nameof(StartAddress), "Dirección inicial fuera de rango.");
            var qty = (ushort)Quantity;
            var fc = ReadFunction.Value;
            switch (fc)
            {
                case FunctionCode.ReadCoils:
                    ShowBits(start, await _master.ReadCoilsAsync(UnitId, (ushort)start, qty)); break;
                case FunctionCode.ReadDiscreteInputs:
                    ShowBits(start, await _master.ReadDiscreteInputsAsync(UnitId, (ushort)start, qty)); break;
                case FunctionCode.ReadHoldingRegisters:
                    ShowRegisters(start, await _master.ReadHoldingRegistersAsync(UnitId, (ushort)start, qty)); break;
                case FunctionCode.ReadInputRegisters:
                    ShowRegisters(start, await _master.ReadInputRegistersAsync(UnitId, (ushort)start, qty)); break;
            }
            var s = _stats.Snapshot();
            SetStatus($"Lectura OK ({s.LastMs:F1} ms) - {DateTime.Now:HH:mm:ss}");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, true);
            if (_transport is { IsConnected: false } && !IsPolling) await DisconnectAsync();
        }
        finally { _busy = false; }
    }

    private void EnsureRows(int start, int count)
    {
        if (Rows.Count == count && Rows.Count > 0 && Rows[0].Address == start) return;
        Rows.Clear();
        for (int i = 0; i < count; i++)
        {
            var row = new RegisterRow(start + i, (start + i + Offset).ToString());
            row.ValueEdited = OnRowValueEdited;
            row.BitEdited = OnRowBitEdited;
            Rows.Add(row);
        }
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
            r.Value = bits[i] ? "1 (ON)" : "0 (OFF)";
            r.Hex = bits[i] ? "1" : "0";
            r.Suppress = false;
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

    private void Reformat()
    {
        if (IsBitArea) return;
        var fmt = Format.Value;
        bool is32 = DataConverter.Is32Bit(fmt);
        for (int i = 0; i < Rows.Count; i++)
        {
            var r = Rows[i];
            r.Suppress = true;
            r.Hex = "0x" + r.Raw.ToString("X4");
            if (is32 && i % 2 == 1) r.Value = "↑";
            else if (is32 && i + 1 >= Rows.Count) r.Value = "(falta 2º registro)";
            else r.Value = DataConverter.Format(r.Raw, i + 1 < Rows.Count ? Rows[i + 1].Raw : (ushort)0, fmt, WordOrder.Value);
            r.Suppress = false;
        }
    }

    private async void OnRowValueEdited(RegisterRow row, string text)
    {
        if (!EditInTable || IsBitArea || _master == null) return;
        if (ReadFunction.Value != FunctionCode.ReadHoldingRegisters) { SetStatus("Solo los Holding Registers (4x) son escribibles.", true); return; }
        try
        {
            var regs = DataConverter.Parse(text, Format.Value, WordOrder.Value);
            if (regs.Length == 1) await _master.WriteSingleRegisterAsync(UnitId, (ushort)row.Address, regs[0]);
            else await _master.WriteMultipleRegistersAsync(UnitId, (ushort)row.Address, regs);
            SetStatus($"Escrito {text} en {row.DisplayAddress}.");
            if (!IsPolling) await ReadAsync();
        }
        catch (Exception ex) { SetStatus("Escritura fallida: " + ex.Message, true); }
    }

    private async void OnRowBitEdited(RegisterRow row, bool value)
    {
        if (!EditInTable || _master == null) return;
        if (ReadFunction.Value != FunctionCode.ReadCoils) { SetStatus("Solo las Coils (0x) son escribibles.", true); return; }
        try
        {
            await _master.WriteSingleCoilAsync(UnitId, (ushort)row.Address, value);
            SetStatus($"Coil {row.DisplayAddress} = {(value ? "ON" : "OFF")}.");
            if (!IsPolling) await ReadAsync();
        }
        catch (Exception ex) { SetStatus("Escritura fallida: " + ex.Message, true); }
    }

    [RelayCommand]
    private async Task WriteAsync()
    {
        if (_master == null) { SetStatus("Conecte primero.", true); return; }
        try
        {
            int addr = WriteAddress - Offset;
            if (addr < 0 || addr > 65535) throw new ArgumentOutOfRangeException(nameof(WriteAddress), "Dirección fuera de rango.");
            var parts = WriteValues.Split(new[] { ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            switch (WriteFunction.Value)
            {
                case FunctionCode.WriteSingleCoil:
                    await _master.WriteSingleCoilAsync(UnitId, (ushort)addr, ParseBool(parts[0])); break;
                case FunctionCode.WriteMultipleCoils:
                    await _master.WriteMultipleCoilsAsync(UnitId, (ushort)addr, parts.Select(ParseBool).ToArray()); break;
                case FunctionCode.WriteSingleRegister:
                {
                    var regs = DataConverter.Parse(parts[0], Format.Value, WordOrder.Value);
                    if (regs.Length != 1) throw new FormatException("FC06 escribe un solo registro: use FC16 para valores de 32 bits.");
                    await _master.WriteSingleRegisterAsync(UnitId, (ushort)addr, regs[0]);
                    break;
                }
                case FunctionCode.WriteMultipleRegisters:
                {
                    var regs = parts.SelectMany(p => DataConverter.Parse(p, Format.Value, WordOrder.Value)).ToArray();
                    await _master.WriteMultipleRegistersAsync(UnitId, (ushort)addr, regs);
                    break;
                }
            }
            SetStatus($"Escritura OK ({_stats.Snapshot().LastMs:F1} ms).");
        }
        catch (Exception ex) { SetStatus("Escritura fallida: " + ex.Message, true); }
    }

    private static bool ParseBool(string s) => s.Trim().ToLowerInvariant() switch
    {
        "1" or "on" or "true" or "si" or "sí" => true,
        "0" or "off" or "false" or "no" => false,
        _ => throw new FormatException($"Valor de coil inválido '{s}' (use 1/0, ON/OFF)."),
    };

    [RelayCommand]
    private void ResetStats() => _stats.Reset();

    /// <summary>Cliente activo (lo reutiliza el escáner de mapa).</summary>
    public ModbusMaster? Client => _master;

    /// <summary>Carga una lectura desde otra pestaña (escáner) y la ejecuta.</summary>
    public async Task LoadReadAsync(FunctionCode fc, int protocolStart, int quantity, bool oneBased)
    {
        OneBased = oneBased;
        ReadFunction = Options.ReadFunctions.First(o => o.Value == fc);
        StartAddress = protocolStart + Offset;
        int max = fc is FunctionCode.ReadCoils or FunctionCode.ReadDiscreteInputs ? PduBuilder.MaxReadBits : PduBuilder.MaxReadRegisters;
        Quantity = Math.Min(quantity, max);
        Rows.Clear();
        await ReadAsync();
    }

    // Petición avanzada: cualquier código de función
    [ObservableProperty] private string _rawFunction = "03";
    [ObservableProperty] private string _rawData = "00 00 00 0A";
    [ObservableProperty] private string _rawResult = "";

    [RelayCommand]
    private async Task SendRawAsync()
    {
        if (_master == null) { SetStatus("Conecte primero.", true); return; }
        try
        {
            var fcBytes = Hex.Parse(RawFunction);
            if (fcBytes.Length != 1) throw new FormatException("El código de función es un byte en hex (ej. 03, 08, 2B).");
            var pdu = new ModbusPdu(fcBytes.Concat(Hex.Parse(RawData)).ToArray());
            var resp = await _master.SendRawAsync(UnitId, pdu);
            var analysis = FrameAnalyzer.Analyze(MbapHeader.BuildAdu(0, UnitId, resp), FrameType.Tcp, FrameRole.Response);
            var lines = analysis.Fields.Skip(4).Select(f => $"{f.Field}: {f.Meaning}   [{f.Bytes}]");
            RawResult = $"Respuesta PDU: {resp}\n" + string.Join("\n", lines)
                        + (analysis.Errors.Count > 0 ? "\n" + string.Join("\n", analysis.Errors.Select(e => "• " + e)) : "");
            SetStatus(resp.IsException ? "El esclavo respondió con excepción." : "Respuesta recibida.", resp.IsException);
        }
        catch (Exception ex) { RawResult = ""; SetStatus("Petición fallida: " + ex.Message, true); }
    }

    private void SetStatus(string text, bool error = false)
    {
        Status = text;
        StatusIsError = error;
    }
}
