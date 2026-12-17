using System.Collections.ObjectModel;
using System.Net;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using MbHero.Core.Slave;
using DataFormat = MbHero.Core.Protocol.DataFormat;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

/// <summary>Esclavo (servidor) Modbus TCP simulado con mapa de memoria editable.</summary>
public partial class SlaveViewModel : ObservableObject
{
    private readonly TrafficMonitor _monitor;
    private readonly DataStore _store = new();
    private readonly SlaveProcessor _processor;
    private TcpSlaveServer? _server;
    private RtuSlaveServer? _rtu;
    private readonly DispatcherTimer _simTimer;
    private bool _refreshPending;
    private int _simTick;

    public SlaveViewModel(TrafficMonitor monitor)
    {
        _monitor = monitor;
        _processor = new SlaveProcessor(_store);
        _area = Options.Areas[3];
        _format = Options.Formats[0];
        _wordOrder = Options.WordOrders[0];
        _store.Changed += (_, _, _) => ScheduleRefresh();
        _simTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _simTimer.Tick += (_, _) => SimulateStep();
        RebuildRows();
    }

    public StatsViewModel Stats { get; } = new();
    public CommStatistics? Statistics => _server?.Statistics ?? _rtu?.Statistics;
    public SerialSettingsViewModel Serial { get; } = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSerial)), NotifyPropertyChangedFor(nameof(IsNetwork))]
    private Option<ConnectionKind> _kind = SerialOptions.SlaveKinds[0];
    public bool IsSerial => Kind.Value == ConnectionKind.Rtu;
    public bool IsNetwork => !IsSerial;
    public ObservableCollection<RegisterRow> Rows { get; } = new();
    public ObservableCollection<string> Clients { get; } = new();

    [ObservableProperty] private string _bindAddress = "0.0.0.0";
    [ObservableProperty] private int _port = 502;
    [ObservableProperty] private string _unitIds = "1";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText))] private bool _isRunning;
    public string StartText => IsRunning ? Loc.T("Detener esclavo") : Loc.T("Iniciar esclavo");

    [ObservableProperty] private int _addressLimit = 65536;
    [ObservableProperty] private int _responseDelayMs;
    [ObservableProperty] private bool _simulate;
    [ObservableProperty] private bool _silentOnInvalid;
    [ObservableProperty] private string _validRanges = "";
    private readonly Dictionary<DataArea, string> _rangeSpecs = new();

    partial void OnSilentOnInvalidChanged(bool value) => _processor.SilentOnInvalidAddress = value;

    [RelayCommand]
    private void ApplyValidRanges()
    {
        try
        {
            _processor.ValidMap.SetRanges(Area.Value, ValidRanges);
            _rangeSpecs[Area.Value] = ValidRanges;
            SetStatus(string.IsNullOrWhiteSpace(ValidRanges) || ValidRanges.Trim() == "*"
                ? $"{Area.Label}: todas las direcciones válidas."
                : $"{Area.Label}: solo responden {ValidRanges}. El resto devuelve excepción 02{(SilentOnInvalid ? " (o no responde)" : "")}.");
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBitArea))] private Option<DataArea> _area;
    [ObservableProperty] private int _viewStart;
    [ObservableProperty] private int _viewCount = 50;
    [ObservableProperty] private bool _oneBased;
    [ObservableProperty] private Option<DataFormat> _format;
    [ObservableProperty] private Option<WordOrder> _wordOrder;
    public bool IsBitArea => Area.Value is DataArea.Coils or DataArea.DiscreteInputs;

    [ObservableProperty] private string _status = "Detenido. Configure puerto y Unit ID y presione Iniciar.";
    [ObservableProperty] private bool _statusIsError;

    partial void OnAreaChanged(Option<DataArea> value)
    {
        ValidRanges = _rangeSpecs.TryGetValue(value.Value, out var spec) ? spec : "";
        RebuildRows();
    }
    partial void OnViewStartChanged(int value) => RebuildRows();
    partial void OnViewCountChanged(int value) => RebuildRows();
    partial void OnOneBasedChanged(bool value) => RebuildRows();
    partial void OnFormatChanged(Option<DataFormat> value) => Refresh();
    partial void OnWordOrderChanged(Option<WordOrder> value) => Refresh();
    partial void OnAddressLimitChanged(int value) => _processor.AddressLimit = Math.Clamp(value, 1, DataStore.Size);
    partial void OnResponseDelayMsChanged(int value) => _processor.ResponseDelayMs = Math.Max(0, value);
    partial void OnSimulateChanged(bool value) { if (value) _simTimer.Start(); else _simTimer.Stop(); }

    [RelayCommand]
    private async Task ToggleStartAsync()
    {
        if (IsRunning)
        {
            if (_server != null) await _server.StopAsync();
            if (_rtu != null) await _rtu.StopAsync();
            _server = null; _rtu = null;
            IsRunning = false;
            Clients.Clear();
            SetStatus("Detenido.");
            return;
        }
        try
        {
            var ids = ParseUnitIds(UnitIds).ToList();
            var idsText = ids.Count == 0 ? "todos" : string.Join(",", ids.OrderBy(x => x));
            if (IsSerial)
            {
                var st = Serial.ToSettings();
                var rtu = new RtuSlaveServer(new SerialChannel(st), _processor, _monitor)
                {
                    DiscardEcho = st.Echo != EchoMode.Off,
                    EndOfFrameSilenceMs = Serial.SilenceMs,
                };
                foreach (var id in ids) rtu.UnitIds.Add(id);
                await rtu.StartAsync();
                _rtu = rtu;
                IsRunning = true;
                OnPropertyChanged(nameof(Statistics));
                SetStatus($"Esclavo RTU en {st.Describe()}, dirección: {idsText}.");
                return;
            }
            var server = new TcpSlaveServer(_processor, _monitor)
            {
                BindAddress = IPAddress.Parse(BindAddress.Trim()),
                Port = Port,
            };
            foreach (var id in ids) server.UnitIds.Add(id);
            server.ClientsChanged += () => Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                Clients.Clear();
                if (_server != null) foreach (var c in _server.Clients) Clients.Add(c);
            });
            server.Start();
            _server = server;
            IsRunning = true;
            OnPropertyChanged(nameof(Statistics));
            SetStatus($"Escuchando en {BindAddress}:{server.LocalPort}, Unit ID: {idsText}. Recuerde permitir el puerto en el Firewall de Windows si el maestro es externo.");
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }

    /// <summary>"1", "1,2,5", "1-10" o "*" (todos).</summary>
    public static IEnumerable<byte> ParseUnitIds(string text)
    {
        text = text.Trim();
        if (text is "" or "*") yield break;
        foreach (var part in text.Split(',', ';', ' ').Where(p => p.Length > 0))
        {
            var range = part.Split('-');
            int a = int.Parse(range[0]), b = range.Length > 1 ? int.Parse(range[1]) : a;
            if (a < 0 || b > 255 || a > b) throw new FormatException($"Rango de Unit ID inválido: {part}");
            for (int i = a; i <= b; i++) yield return (byte)i;
        }
    }

    private int Offset => OneBased ? 1 : 0;

    private void RebuildRows()
    {
        Rows.Clear();
        int start = Math.Clamp(ViewStart - Offset, 0, DataStore.Size - 1);
        int count = Math.Clamp(ViewCount, 1, Math.Min(1000, DataStore.Size - start));
        for (int i = 0; i < count; i++)
        {
            var r = new RegisterRow(start + i, (start + i + Offset).ToString())
            {
                ValueEdited = OnValueEdited,
                BitEdited = OnBitEdited,
            };
            Rows.Add(r);
        }
        Refresh();
    }

    private void ScheduleRefresh()
    {
        if (_refreshPending) return;
        _refreshPending = true;
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _refreshPending = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        if (Rows.Count == 0) return;
        int start = Rows[0].Address, count = Rows.Count;
        if (IsBitArea)
        {
            var bits = _store.ReadBits(Area.Value, start, count);
            for (int i = 0; i < count; i++)
            {
                var r = Rows[i];
                r.Suppress = true;
                r.Bit = bits[i];
                r.Value = bits[i] ? "1" : "0";
                r.Hex = bits[i] ? "ON" : "OFF";
                r.Suppress = false;
            }
        }
        else
        {
            var regs = _store.ReadRegisters(Area.Value, start, Math.Min(count + 1, DataStore.Size - start));
            bool is32 = DataConverter.Is32Bit(Format.Value);
            for (int i = 0; i < count; i++)
            {
                var r = Rows[i];
                r.Suppress = true;
                r.Raw = regs[i];
                r.Hex = "0x" + regs[i].ToString("X4");
                r.Value = is32 && i % 2 == 1 ? "↑"
                    : DataConverter.Format(regs[i], i + 1 < regs.Length ? regs[i + 1] : (ushort)0, Format.Value, WordOrder.Value);
                r.Suppress = false;
            }
        }
    }

    private void OnValueEdited(RegisterRow row, string text)
    {
        if (IsBitArea) return;
        try
        {
            var regs = DataConverter.Parse(text, Format.Value, WordOrder.Value);
            _store.WriteRegisters(Area.Value, row.Address, regs);
            SetStatus($"{Area.Label} {row.DisplayAddress} = {text}");
        }
        catch (Exception ex) { SetStatus("Valor inválido: " + ex.Message, true); ScheduleRefresh(); }
    }

    private void OnBitEdited(RegisterRow row, bool value)
    {
        if (!IsBitArea) return;
        _store.WriteBits(Area.Value, row.Address, new[] { value });
    }

    /// <summary>Simulación: rampa en IR/HR visibles y bits alternando, para ver datos "vivos" desde el maestro.</summary>
    private void SimulateStep()
    {
        _simTick++;
        int start = Rows.Count > 0 ? Rows[0].Address : 0;
        var ramp = Enumerable.Range(0, 10).Select(i => (ushort)((_simTick * (i + 1)) % 65536)).ToArray();
        _store.WriteRegisters(DataArea.InputRegisters, start, ramp);
        _store.WriteBits(DataArea.DiscreteInputs, start, Enumerable.Range(0, 8).Select(i => ((_simTick >> i) & 1) == 1).ToArray());
    }

    [RelayCommand]
    private void ClearMemory()
    {
        int start = Rows.Count > 0 ? Rows[0].Address : 0;
        if (IsBitArea) _store.WriteBits(Area.Value, start, new bool[Rows.Count]);
        else _store.WriteRegisters(Area.Value, start, new ushort[Rows.Count]);
    }

    [RelayCommand]
    private void ResetStats() => _server?.Statistics.Reset();

    private void SetStatus(string text, bool error = false) { Status = text; StatusIsError = error; }
}
