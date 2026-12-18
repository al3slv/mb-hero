using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Profiles;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using MbHero.Core.Slave;
using Microsoft.Win32;
using DataFormat = MbHero.Core.Protocol.DataFormat;

using MbHero.App.Localization;
using MbHero.App.Services;

namespace MbHero.App.ViewModels;

/// <summary>Un equipo simulado de la lista (envoltorio editable de SimulatedSlave).</summary>
public partial class SlaveDeviceViewModel : ObservableObject
{
    public SlaveDeviceViewModel(SimulatedSlave slave)
    {
        Slave = slave;
        _name = slave.Name;
        _unitIds = slave.UnitIds;
        _enabled = slave.Enabled;
        _onlyMapped = slave.OnlyMapped;
    }

    public SimulatedSlave Slave { get; }
    public event Action? RoutingChanged;
    public Dictionary<DataArea, string> RangeSpecs { get; } = new();

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _unitIds;
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _onlyMapped;

    public int MapCount => Slave.Map.Count;
    public void NotifyMap() => OnPropertyChanged(nameof(MapCount));

    partial void OnNameChanged(string value) => Slave.Name = value;
    partial void OnUnitIdsChanged(string value) { Slave.UnitIds = value; RoutingChanged?.Invoke(); }
    partial void OnEnabledChanged(bool value) { Slave.Enabled = value; RoutingChanged?.Invoke(); }
    partial void OnOnlyMappedChanged(bool value) => Slave.OnlyMapped = value;
}

/// <summary>
/// Esclavo Modbus simulado (TCP o RTU). Uno o varios equipos en el mismo puerto/bus,
/// cada uno con su Unit ID, memoria y mapa (importable desde Excel/CSV y guardable en .mbsim).
/// </summary>
public partial class SlaveViewModel : ObservableObject
{
    private readonly TrafficMonitor _monitor;
    private readonly SlaveRouter _router = new();
    private TcpSlaveServer? _server;
    private RtuSlaveServer? _rtu;
    private readonly DispatcherTimer _simTimer;
    private readonly Stopwatch _simClock = new();
    private bool _refreshPending;
    private bool _loadingRows;
    private int _simTick;
    private DataStore? _watchedStore;

    public SlaveViewModel(TrafficMonitor monitor)
    {
        _monitor = monitor;
        _area = Options.Areas[3];
        _format = Options.Formats[0];
        _wordOrder = Options.WordOrders[0];
        _simTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _simTimer.Tick += (_, _) => SimulateStep();
        AddDeviceCore(new SimulatedSlave { Name = Loc.T("Equipo 1"), UnitIds = "1" });
        SelectedDevice = Devices[0];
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
    public ObservableCollection<SlaveDeviceViewModel> Devices { get; } = new();

    [ObservableProperty] private string _bindAddress = "0.0.0.0";
    [ObservableProperty] private int _port = 502;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText))] private bool _isRunning;
    public string StartText => IsRunning ? Loc.T("Detener esclavo") : Loc.T("Iniciar esclavo");

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDevice))] private SlaveDeviceViewModel? _selectedDevice;
    public bool HasDevice => SelectedDevice != null;
    private SimulatedSlave? Dev => SelectedDevice?.Slave;
    private DataStore Store => Dev?.Store ?? _emptyStore;
    private readonly DataStore _emptyStore = new();

    // Opciones del equipo seleccionado
    [ObservableProperty] private int _addressLimit = 65536;
    [ObservableProperty] private int _responseDelayMs;
    [ObservableProperty] private bool _simulate;
    [ObservableProperty] private bool _silentOnInvalid;
    [ObservableProperty] private string _validRanges = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBitArea))] private Option<DataArea> _area;
    [ObservableProperty] private int _viewStart;
    [ObservableProperty] private int _viewCount = 50;
    [ObservableProperty] private bool _oneBased;
    [ObservableProperty] private Option<DataFormat> _format;
    [ObservableProperty] private Option<WordOrder> _wordOrder;
    public bool IsBitArea => Area.Value is DataArea.Coils or DataArea.DiscreteInputs;

    [ObservableProperty] private string _status = "Detenido. Configure puerto y equipos y presione Iniciar.";
    [ObservableProperty] private bool _statusIsError;

    partial void OnSelectedDeviceChanged(SlaveDeviceViewModel? value)
    {
        if (_watchedStore != null) _watchedStore.Changed -= OnStoreChanged;
        _watchedStore = value?.Slave.Store;
        if (_watchedStore != null) _watchedStore.Changed += OnStoreChanged;
        if (value != null)
        {
            var p = value.Slave.Processor;
            _addressLimit = p.AddressLimit; OnPropertyChanged(nameof(AddressLimit));
            _responseDelayMs = p.ResponseDelayMs; OnPropertyChanged(nameof(ResponseDelayMs));
            _silentOnInvalid = p.SilentOnInvalidAddress; OnPropertyChanged(nameof(SilentOnInvalid));
            ValidRanges = value.RangeSpecs.TryGetValue(Area.Value, out var spec) ? spec : "";
        }
        RebuildRows();
    }

    private void OnStoreChanged(DataArea a, int s, int c) => ScheduleRefresh();

    partial void OnSilentOnInvalidChanged(bool value) { if (Dev != null) Dev.Processor.SilentOnInvalidAddress = value; }
    partial void OnAddressLimitChanged(int value) { if (Dev != null) Dev.Processor.AddressLimit = Math.Clamp(value, 1, DataStore.Size); }
    partial void OnResponseDelayMsChanged(int value) { if (Dev != null) Dev.Processor.ResponseDelayMs = Math.Max(0, value); }
    partial void OnSimulateChanged(bool value)
    {
        if (value) { _simClock.Start(); _simTimer.Start(); }
        else { _simTimer.Stop(); _simClock.Stop(); }
    }

    [RelayCommand]
    private void ApplyValidRanges()
    {
        if (SelectedDevice == null) return;
        try
        {
            SelectedDevice.Slave.Processor.ValidMap.SetRanges(Area.Value, ValidRanges);
            SelectedDevice.RangeSpecs[Area.Value] = ValidRanges;
            SetStatus(string.IsNullOrWhiteSpace(ValidRanges) || ValidRanges.Trim() == "*"
                ? $"{Area.Label}: todas las direcciones válidas."
                : $"{Area.Label}: solo responden {ValidRanges}. El resto devuelve excepción 02{(SilentOnInvalid ? " (o no responde)" : "")}.");
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }

    partial void OnAreaChanged(Option<DataArea> value)
    {
        ValidRanges = SelectedDevice != null && SelectedDevice.RangeSpecs.TryGetValue(value.Value, out var spec) ? spec : "";
        RebuildRows();
    }
    partial void OnViewStartChanged(int value) => RebuildRows();
    partial void OnViewCountChanged(int value) => RebuildRows();
    partial void OnOneBasedChanged(bool value) => RebuildRows();
    partial void OnFormatChanged(Option<DataFormat> value) => Refresh();
    partial void OnWordOrderChanged(Option<WordOrder> value) => Refresh();

    // ---------- Equipos ----------

    private SlaveDeviceViewModel AddDeviceCore(SimulatedSlave slave)
    {
        var d = new SlaveDeviceViewModel(slave);
        d.RoutingChanged += UpdateRouting;
        Devices.Add(d);
        UpdateRouting();
        return d;
    }

    private string NextFreeId()
    {
        var used = new HashSet<byte>();
        foreach (var d in Devices) try { foreach (var id in d.Slave.ParsedIds()) used.Add(id); } catch { /* ignorar */ }
        for (int i = 1; i <= 247; i++) if (!used.Contains((byte)i)) return i.ToString();
        return "248";
    }

    [RelayCommand]
    private void AddDevice()
    {
        var id = NextFreeId();
        SelectedDevice = AddDeviceCore(new SimulatedSlave { Name = Loc.T("Equipo") + " " + id, UnitIds = id });
    }

    [RelayCommand]
    private void DuplicateDevice()
    {
        if (SelectedDevice == null) return;
        var f = SimulationFile.From(SelectedDevice.Slave);
        f.Name += " (2)";
        f.UnitIds = NextFreeId();
        SelectedDevice = AddDeviceCore(SimulationFile.ToSlave(f));
    }

    [RelayCommand]
    private void RemoveDevice()
    {
        if (SelectedDevice == null) return;
        var i = Devices.IndexOf(SelectedDevice);
        SelectedDevice.RoutingChanged -= UpdateRouting;
        Devices.Remove(SelectedDevice);
        UpdateRouting();
        SelectedDevice = Devices.Count == 0 ? null : Devices[Math.Clamp(i, 0, Devices.Count - 1)];
    }

    /// <summary>Reconstruye la tabla Unit ID → equipo. Funciona también con el esclavo en marcha.</summary>
    private void UpdateRouting()
    {
        try
        {
            _router.Set(Devices.Where(d => d.Enabled).Select(d => (d.Slave.ParsedIds(), d.Slave.Processor)).ToList());
            if (IsRunning) SetStatus($"Equipos activos: {Describe()}.");
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }

    private string Describe() =>
        string.Join("  ·  ", Devices.Where(d => d.Enabled).Select(d => $"{d.Name} (ID {(string.IsNullOrWhiteSpace(d.UnitIds) || d.UnitIds.Trim() == "*" ? Loc.T("todos") : d.UnitIds)})"));

    [RelayCommand]
    private void ImportMap()
    {
        var dlg = new OpenFileDialog { Filter = Loc.T("Mapa Modbus") + " (*.csv;*.xlsx;*.txt)|*.csv;*.xlsx;*.txt|" + Loc.T("Todos") + " (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var res = MapImporter.ImportFile(dlg.FileName, OneBased);
            if (res.Entries.Count == 0) { SetStatus("El archivo no tiene filas válidas.", true); return; }
            var id = NextFreeId();
            var slave = new SimulatedSlave { Name = Path.GetFileNameWithoutExtension(dlg.FileName), UnitIds = id, DefaultOrder = WordOrder.Value };
            slave.LoadMap(res.Entries);
            var warnings = res.Warnings.Concat(slave.ApplyInitialValues()).ToList();
            var dev = AddDeviceCore(slave);
            SelectedDevice = dev;
            var first = res.Entries.OrderBy(e => e.Area).ThenBy(e => e.Address).First();
            Area = Options.Areas.First(a => a.Value == first.Area);
            ViewStart = Math.Max(0, first.Address) + (OneBased ? 1 : 0);
            SetStatus($"Equipo '{slave.Name}' creado con {res.Entries.Count} registros, Unit ID {id}." +
                      (warnings.Count > 0 ? $" {warnings.Count} advertencias: {string.Join(" ", warnings.Take(3))}" : ""), warnings.Count > 0);
        }
        catch (Exception ex) { SetStatus("No se pudo importar: " + ex.Message, true); }
    }

    [RelayCommand]
    private void ExportDeviceMap()
    {
        if (Dev == null) return;
        if (Dev.Map.Count == 0) { SetStatus("El equipo no tiene mapa. Escriba una etiqueta en las filas o importe un mapa.", true); return; }
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = Dev.Name + ".csv" };
        if (dlg.ShowDialog() != true) return;
        Dev.CaptureValues();
        File.WriteAllText(dlg.FileName, MapImporter.ExportCsv(Dev.Map, OneBased, withValues: true), new UTF8Encoding(true));
        SetStatus($"Mapa exportado: {dlg.FileName}. Se puede editar en Excel y volver a importar.");
    }

    [RelayCommand]
    private void ResetValues()
    {
        if (Dev == null) return;
        var w = Dev.ApplyInitialValues();
        SetStatus(w.Count == 0 ? "Valores iniciales del mapa restablecidos." : string.Join(" ", w), w.Count > 0);
    }

    [RelayCommand]
    private void SaveSimulation()
    {
        Directory.CreateDirectory(AppSettings.SimulationsFolder);
        var dlg = new SaveFileDialog
        {
            Filter = Loc.T("Simulación MB-Hero") + " (*.mbsim)|*.mbsim",
            InitialDirectory = AppSettings.SimulationsFolder,
            FileName = (Devices.Count == 1 ? Devices[0].Name : "Simulacion") + ".mbsim",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            ToFile().Save(dlg.FileName);
            SetStatus($"Simulación guardada: {dlg.FileName}. Se puede compartir con otros usuarios de MB-Hero.");
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }

    [RelayCommand]
    private void OpenSimulation()
    {
        var dlg = new OpenFileDialog
        {
            Filter = Loc.T("Simulación MB-Hero") + " (*.mbsim)|*.mbsim|" + Loc.T("Todos") + " (*.*)|*.*",
            InitialDirectory = Directory.Exists(AppSettings.SimulationsFolder) ? AppSettings.SimulationsFolder : "",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var file = SimulationFile.Load(dlg.FileName);
            var add = Devices.Count > 0 && MessageBox.Show(Loc.T("¿Agregar a los equipos actuales? (No = reemplazarlos)"), "MB-Hero",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            LoadFile(file, add);
            SetStatus($"Simulación abierta: {file.Slaves.Count} equipo(s).");
        }
        catch (Exception ex) { SetStatus("No se pudo abrir: " + ex.Message, true); }
    }

    public SimulationFile ToFile()
    {
        var f = new SimulationFile();
        foreach (var d in Devices) f.Slaves.Add(SimulationFile.From(d.Slave));
        return f;
    }

    public void LoadFile(SimulationFile file, bool add = false)
    {
        if (!add)
        {
            foreach (var d in Devices) d.RoutingChanged -= UpdateRouting;
            Devices.Clear();
        }
        SlaveDeviceViewModel? last = null;
        foreach (var s in file.Slaves) last = AddDeviceCore(SimulationFile.ToSlave(s));
        UpdateRouting();
        if (last != null) SelectedDevice = add ? last : Devices[0];
        else if (Devices.Count == 0) AddDevice();
    }

    // ---------- Servidor ----------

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
            if (!Devices.Any(d => d.Enabled)) { SetStatus("No hay equipos activos. Agregue o active al menos uno.", true); return; }
            _router.Set(Devices.Where(d => d.Enabled).Select(d => (d.Slave.ParsedIds(), d.Slave.Processor)).ToList());
            var fallback = Devices.First(d => d.Enabled).Slave.Processor;
            if (IsSerial)
            {
                var st = Serial.ToSettings();
                var rtu = new RtuSlaveServer(new SerialChannel(st), fallback, _monitor)
                {
                    DiscardEcho = st.Echo != EchoMode.Off,
                    EndOfFrameSilenceMs = Serial.SilenceMs,
                    Router = _router,
                };
                await rtu.StartAsync();
                _rtu = rtu;
                IsRunning = true;
                OnPropertyChanged(nameof(Statistics));
                SetStatus($"Esclavo RTU en {st.Describe()}. {Describe()}.");
                return;
            }
            var server = new TcpSlaveServer(fallback, _monitor)
            {
                BindAddress = IPAddress.Parse(BindAddress.Trim()),
                Port = Port,
                Router = _router,
            };
            server.ClientsChanged += () => Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                Clients.Clear();
                if (_server != null) foreach (var c in _server.Clients) Clients.Add(c);
            });
            server.Start();
            _server = server;
            IsRunning = true;
            OnPropertyChanged(nameof(Statistics));
            SetStatus($"Escuchando en {BindAddress}:{server.LocalPort}. {Describe()}. Recuerde permitir el puerto en el Firewall de Windows si el maestro es externo.");
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }

    // ---------- Tabla de memoria ----------

    private int Offset => OneBased ? 1 : 0;

    private void RebuildRows()
    {
        foreach (var r in Rows) r.PropertyChanged -= OnRowPropertyChanged;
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
            r.PropertyChanged += OnRowPropertyChanged;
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
        _loadingRows = true;
        try
        {
            int start = Rows[0].Address, count = Rows.Count;
            if (IsBitArea)
            {
                var bits = Store.ReadBits(Area.Value, start, count);
                for (int i = 0; i < count; i++)
                {
                    var r = Rows[i];
                    r.Suppress = true;
                    ApplyEntry(r);
                    r.Bit = bits[i];
                    r.Value = bits[i] ? "1" : "0";
                    r.Hex = bits[i] ? "ON" : "OFF";
                    r.Suppress = false;
                }
            }
            else
            {
                var regs = Store.ReadRegisters(Area.Value, start, Math.Min(count + 1, DataStore.Size - start));
                bool is32 = DataConverter.Is32Bit(Format.Value);
                for (int i = 0; i < count; i++)
                {
                    var r = Rows[i];
                    r.Suppress = true;
                    r.Raw = regs[i];
                    r.Hex = "0x" + regs[i].ToString("X4");
                    var e = ApplyEntry(r);
                    if (e != null)
                        r.Value = r.Address == e.Address ? Dev!.ReadValue(e) : "↑";
                    else
                        r.Value = is32 && i % 2 == 1 ? "↑"
                            : DataConverter.Format(regs[i], i + 1 < regs.Length ? regs[i + 1] : (ushort)0, Format.Value, WordOrder.Value);
                    r.Suppress = false;
                }
            }
        }
        finally { _loadingRows = false; }
    }

    /// <summary>Copia etiqueta, unidad y simulación del mapa a la fila. Devuelve la entrada que cubre la dirección.</summary>
    private MapEntry? ApplyEntry(RegisterRow r)
    {
        var e = Dev?.FindEntry(Area.Value, r.Address);
        bool own = e != null && e.Address == r.Address;
        r.Label = own ? e!.Label : "";
        r.Unit = own ? e!.Unit : "";
        r.Sim = own ? e!.Sim : "";
        return e;
    }

    /// <summary>Editar etiqueta, unidad o simulación en la tabla crea o actualiza la entrada del mapa.</summary>
    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loadingRows || Dev == null || sender is not RegisterRow r) return;
        if (e.PropertyName is not (nameof(RegisterRow.Label) or nameof(RegisterRow.Unit) or nameof(RegisterRow.Sim))) return;
        var old = Dev.Map.FirstOrDefault(x => x.Area == Area.Value && x.Address == r.Address);
        bool empty = r.Label.Trim().Length == 0 && r.Unit.Trim().Length == 0 && r.Sim.Trim().Length == 0;
        MapEntry? updated;
        if (empty) updated = null;
        else if (old != null) updated = old with { Label = r.Label.Trim(), Unit = r.Unit.Trim(), Sim = r.Sim.Trim() };
        else
        {
            var fmt = IsBitArea ? DataFormat.Unsigned16 : Format.Value;
            updated = new MapEntry(Area.Value, r.Address, r.Label.Trim(), fmt, 1, 0, r.Unit.Trim(), -1, WordOrder.Value) { Sim = r.Sim.Trim() };
        }
        if (updated != null && updated.Sim.Length > 0 && SimPattern.Parse(updated.Sim) == null)
            SetStatus($"Simulación '{updated.Sim}' no reconocida. Use: rampa 0 100 60 · seno 0 100 60 · triangulo 0 100 60 · aleatorio 0 100 · contador · alternar 5", true);
        Dev.SetEntry(old, updated);
        SelectedDevice!.NotifyMap();
        ScheduleRefresh();
    }

    private void OnValueEdited(RegisterRow row, string text)
    {
        if (IsBitArea || Dev == null) return;
        try
        {
            var e = Dev.FindEntry(Area.Value, row.Address);
            if (e != null && e.Address == row.Address)
            {
                Dev.WriteValue(e, text);
                Dev.SetEntry(e, e with { Value = text.Trim() });
            }
            else
            {
                var regs = DataConverter.Parse(text, Format.Value, WordOrder.Value);
                Store.WriteRegisters(Area.Value, row.Address, regs);
            }
            SetStatus($"{Area.Label} {row.DisplayAddress} = {text}");
        }
        catch (Exception ex) { SetStatus("Valor inválido: " + ex.Message, true); ScheduleRefresh(); }
    }

    private void OnBitEdited(RegisterRow row, bool value)
    {
        if (!IsBitArea) return;
        Store.WriteBits(Area.Value, row.Address, new[] { value });
    }

    /// <summary>
    /// Simulación: cada equipo con mapa aplica su comportamiento (rampa, seno...).
    /// Los equipos sin simulación definida usan la rampa de demostración en IR y DI.
    /// </summary>
    private void SimulateStep()
    {
        _simTick++;
        double t = _simClock.Elapsed.TotalSeconds;
        foreach (var d in Devices.Where(d => d.Enabled))
        {
            var s = d.Slave;
            if (s.Map.Any(e => SimPattern.Parse(e.Sim) != null)) { s.Step(t); continue; }
            if (_simTick % 2 != 0) continue;
            int tick = _simTick / 2;
            int start = d == SelectedDevice && Rows.Count > 0 && Area.Value == DataArea.InputRegisters ? Rows[0].Address : 0;
            s.Store.WriteRegisters(DataArea.InputRegisters, start, Enumerable.Range(0, 10).Select(i => (ushort)((tick * (i + 1)) % 65536)).ToArray());
            s.Store.WriteBits(DataArea.DiscreteInputs, start, Enumerable.Range(0, 8).Select(i => ((tick >> i) & 1) == 1).ToArray());
        }
    }

    [RelayCommand]
    private void ClearMemory()
    {
        int start = Rows.Count > 0 ? Rows[0].Address : 0;
        if (IsBitArea) Store.WriteBits(Area.Value, start, new bool[Rows.Count]);
        else Store.WriteRegisters(Area.Value, start, new ushort[Rows.Count]);
    }

    [RelayCommand]
    private void ResetStats() => Statistics?.Reset();

    private void SetStatus(string text, bool error = false) { Status = text; StatusIsError = error; }
}
