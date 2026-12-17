using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using MbHero.Core.Transport;

namespace MbHero.App.ViewModels;

/// <summary>Maestro Modbus: conexión (TCP / RTU / RTU sobre TCP), ventanas de lectura, escritura y petición avanzada.</summary>
public partial class MasterViewModel : ObservableObject
{
    private readonly TrafficMonitor _monitor;
    private readonly CommStatistics _stats = new();
    private IModbusTransport? _transport;
    private ModbusMaster? _master;
    private int _blockCounter;

    public MasterViewModel(TrafficMonitor monitor)
    {
        _monitor = monitor;
        _writeFunction = Options.WriteFunctions[1];
        _writeFormat = Options.Formats[0];
        _writeWordOrder = Options.WordOrders[0];
        _kind = SerialOptions.MasterKinds[0];
        AddBlock();
    }

    public StatsViewModel Stats { get; } = new();
    public CommStatistics Statistics => _stats;
    public SerialSettingsViewModel Serial { get; } = new();

    // Ventanas de lectura
    public ObservableCollection<ReadBlockViewModel> Blocks { get; } = new();
    [ObservableProperty] private ReadBlockViewModel? _selectedBlock;
    /// <summary>Filas marcadas "En panel" de todas las lecturas.</summary>
    public ObservableCollection<RegisterRow> PanelRows { get; } = new();
    public event Action<ReadBlockViewModel>? BlockRefreshed;

    // Conexión
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSerial)), NotifyPropertyChangedFor(nameof(IsNetwork))]
    private Option<ConnectionKind> _kind;
    [ObservableProperty] private string _host = "127.0.0.1";
    [ObservableProperty] private int _port = 502;
    [ObservableProperty] private byte _unitId = 1;
    [ObservableProperty] private int _timeoutMs = 1000;
    [ObservableProperty] private int _retries;
    [ObservableProperty] private int _minIntervalMs;
    [ObservableProperty] private bool _autoReconnect = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConnectText))] private bool _isConnected;
    [ObservableProperty] private bool _editInTable = true;
    public string ConnectText => IsConnected ? "Desconectar" : "Conectar";
    public bool IsSerial => Kind.Value == ConnectionKind.Rtu;
    public bool IsNetwork => !IsSerial;
    public IModbusTransport? Transport => _transport;
    /// <summary>Cliente activo (lo reutilizan el escáner y las herramientas).</summary>
    public ModbusMaster? Client => _master;
    public bool IsTransportOpen => _transport?.IsConnected == true;
    public string ConnectionLabel => IsSerial ? Serial.ToSettings().Describe() : $"{Host}:{Port}";

    // Escritura
    [ObservableProperty] private Option<FunctionCode> _writeFunction;
    [ObservableProperty] private int _writeAddress;
    [ObservableProperty] private string _writeValues = "0";
    [ObservableProperty] private bool _writeOneBased;
    [ObservableProperty] private Option<DataFormat> _writeFormat;
    [ObservableProperty] private Option<WordOrder> _writeWordOrder;

    // Petición avanzada
    [ObservableProperty] private string _rawFunction = "03";
    [ObservableProperty] private string _rawData = "00 00 00 0A";
    [ObservableProperty] private string _rawResult = "";

    // Estado
    [ObservableProperty] private string _status = "Desconectado. Elija el tipo de conexión y presione Conectar.";
    [ObservableProperty] private bool _statusIsError;

    partial void OnKindChanged(Option<ConnectionKind> value)
    {
        if (value.Value == ConnectionKind.RtuOverTcp && Port == 502) Port = 4001;
        if (value.Value == ConnectionKind.Tcp && Port == 4001) Port = 502;
    }
    partial void OnTimeoutMsChanged(int value) { if (_transport != null) _transport.TimeoutMs = value; }
    partial void OnRetriesChanged(int value) { if (_master != null) _master.Retries = value; }
    partial void OnMinIntervalMsChanged(int value) { if (_master != null) _master.MinRequestIntervalMs = Math.Max(0, value); }

    [RelayCommand]
    private void NewBlock() => AddBlock();

    public ReadBlockViewModel AddBlock()
    {
        var b = new ReadBlockViewModel(this, $"Lectura {++_blockCounter}");
        b.Refreshed += blk => BlockRefreshed?.Invoke(blk);
        Blocks.Add(b);
        SelectedBlock = b;
        return b;
    }

    [RelayCommand]
    private void RemoveBlock(ReadBlockViewModel? block)
    {
        block ??= SelectedBlock;
        if (block == null || Blocks.Count <= 1) return;
        block.StopPolling();
        foreach (var r in block.Rows.Where(r => r.InPanel).ToList()) PanelRows.Remove(r);
        foreach (var r in block.Rows) r.InTrend = false;
        Blocks.Remove(block);
        SelectedBlock = Blocks.LastOrDefault();
    }

    internal void OnPanelChanged(RegisterRow r)
    {
        if (r.InPanel && !PanelRows.Contains(r)) PanelRows.Add(r);
        else if (!r.InPanel) PanelRows.Remove(r);
    }

    [RelayCommand]
    private async Task ToggleConnectAsync()
    {
        if (IsConnected) { await DisconnectAsync(); return; }
        try
        {
            _transport = CreateTransport();
            SetStatus($"Conectando a {ConnectionLabel}...");
            await _transport.ConnectAsync();
            _master = new ModbusMaster(_transport, _stats) { Retries = Retries, MinRequestIntervalMs = Math.Max(0, MinIntervalMs) };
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

    public async Task DisconnectAsync()
    {
        foreach (var b in Blocks) b.StopPolling();
        if (_transport != null) await _transport.DisposeAsync();
        _transport = null; _master = null;
        IsConnected = false;
        SetStatus("Desconectado.");
    }

    /// <summary>Reconexión automática durante el sondeo.</summary>
    internal async Task EnsureConnectedAsync(CancellationToken ct)
    {
        if (_transport == null || _transport.IsConnected || !AutoReconnect) return;
        try { await _transport.ConnectAsync(ct); SetStatus("Reconectado."); }
        catch (Exception ex) when (ex is not OperationCanceledException) { SetStatus("Reconexión fallida: " + ex.Message, true); }
    }

    internal async Task OnReadErrorAsync(bool polling)
    {
        if (_transport is { IsConnected: false } && !polling) await DisconnectAsync();
    }

    [RelayCommand]
    private async Task ReadAllAsync()
    {
        foreach (var b in Blocks) await b.ReadAsync();
    }

    [RelayCommand]
    private void PollAll()
    {
        if (!IsConnected) { SetStatus("Conecte primero.", true); return; }
        bool anyStopped = Blocks.Any(b => !b.IsPolling);
        foreach (var b in Blocks)
            if (b.IsPolling != anyStopped) b.TogglePollCommand.Execute(null);
    }

    /// <summary>Carga una lectura desde otra pestaña (escáner) en una ventana nueva y la ejecuta.</summary>
    public async Task LoadReadAsync(FunctionCode fc, int protocolStart, int quantity, bool oneBased)
    {
        var b = SelectedBlock is { Rows.Count: 0, IsPolling: false } ? SelectedBlock : AddBlock();
        b.OneBased = oneBased;
        b.ReadFunction = Options.ReadFunctions.First(o => o.Value == fc);
        b.StartAddress = protocolStart + (oneBased ? 1 : 0);
        int max = fc is FunctionCode.ReadCoils or FunctionCode.ReadDiscreteInputs ? PduBuilder.MaxReadBits : PduBuilder.MaxReadRegisters;
        b.Quantity = Math.Min(quantity, max);
        b.Name = $"{b.AreaPrefix}{b.StartAddress}";
        await b.ReadAsync();
    }

    [RelayCommand]
    private async Task WriteAsync()
    {
        if (_master == null) { SetStatus("Conecte primero.", true); return; }
        try
        {
            int addr = WriteAddress - (WriteOneBased ? 1 : 0);
            if (addr < 0 || addr > 65535) throw new ArgumentOutOfRangeException(nameof(WriteAddress), "Dirección fuera de rango.");
            var parts = WriteValues.Split(new[] { ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) throw new FormatException("Ingrese al menos un valor.");
            switch (WriteFunction.Value)
            {
                case FunctionCode.WriteSingleCoil:
                    await _master.WriteSingleCoilAsync(UnitId, (ushort)addr, ParseBool(parts[0])); break;
                case FunctionCode.WriteMultipleCoils:
                    await _master.WriteMultipleCoilsAsync(UnitId, (ushort)addr, parts.Select(ParseBool).ToArray()); break;
                case FunctionCode.WriteSingleRegister:
                {
                    var regs = DataConverter.Parse(parts[0], WriteFormat.Value, WriteWordOrder.Value);
                    if (regs.Length != 1) throw new FormatException("FC06 escribe un solo registro: use FC16 para valores de 32 bits.");
                    await _master.WriteSingleRegisterAsync(UnitId, (ushort)addr, regs[0]);
                    break;
                }
                case FunctionCode.WriteMultipleRegisters:
                {
                    var regs = parts.SelectMany(p => DataConverter.Parse(p, WriteFormat.Value, WriteWordOrder.Value)).ToArray();
                    await _master.WriteMultipleRegistersAsync(UnitId, (ushort)addr, regs);
                    break;
                }
            }
            SetStatus($"Escritura OK ({_stats.Snapshot().LastMs:F1} ms).");
            foreach (var b in Blocks.Where(b => !b.IsPolling && b.Rows.Count > 0)) await b.ReadAsync();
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

    [RelayCommand]
    private void ResetStats() => _stats.Reset();

    public void SetStatus(string text, bool error = false)
    {
        Status = text;
        StatusIsError = error;
    }
}
