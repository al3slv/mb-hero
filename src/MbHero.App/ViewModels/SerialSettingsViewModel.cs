using System.Collections.ObjectModel;
using System.IO.Ports;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Serial;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

public enum ConnectionKind { Tcp, Rtu, RtuOverTcp }

public static class SerialOptions
{
    public static IReadOnlyList<int> BaudRates { get; } = new[] { 1200, 2400, 4800, 9600, 14400, 19200, 38400, 57600, 115200, 230400 };
    public static IReadOnlyList<int> DataBits { get; } = new[] { 8, 7 };
    public static IReadOnlyList<Option<Parity>> Parities { get; } = new[]
    {
        new Option<Parity>(Loc.T("Ninguna (N)"), Parity.None),
        new Option<Parity>(Loc.T("Par (E)"), Parity.Even),
        new Option<Parity>(Loc.T("Impar (O)"), Parity.Odd),
    };
    public static IReadOnlyList<Option<StopBits>> StopBits { get; } = new[]
    {
        new Option<StopBits>(Loc.T("1"), System.IO.Ports.StopBits.One),
        new Option<StopBits>(Loc.T("2"), System.IO.Ports.StopBits.Two),
    };
    public static IReadOnlyList<Option<RtsMode>> RtsModes { get; } = new[]
    {
        new Option<RtsMode>(Loc.T("Automático (conversor)"), RtsMode.None),
        new Option<RtsMode>(Loc.T("RTS alto al transmitir"), RtsMode.HighOnTransmit),
        new Option<RtsMode>(Loc.T("RTS bajo al transmitir"), RtsMode.LowOnTransmit),
    };
    public static IReadOnlyList<Option<EchoMode>> EchoModes { get; } = new[]
    {
        new Option<EchoMode>(Loc.T("Auto (detectar)"), EchoMode.Auto),
        new Option<EchoMode>(Loc.T("Sí, descartar eco"), EchoMode.On),
        new Option<EchoMode>(Loc.T("No hay eco"), EchoMode.Off),
    };
    public static IReadOnlyList<Option<ConnectionKind>> MasterKinds { get; } = new[]
    {
        new Option<ConnectionKind>(Loc.T("Modbus TCP"), ConnectionKind.Tcp),
        new Option<ConnectionKind>(Loc.T("Modbus RTU (puerto COM)"), ConnectionKind.Rtu),
        new Option<ConnectionKind>(Loc.T("RTU sobre TCP (conversor serie-Ethernet)"), ConnectionKind.RtuOverTcp),
    };
    public static IReadOnlyList<Option<ConnectionKind>> SlaveKinds { get; } = new[]
    {
        new Option<ConnectionKind>(Loc.T("Modbus TCP"), ConnectionKind.Tcp),
        new Option<ConnectionKind>(Loc.T("Modbus RTU (puerto COM)"), ConnectionKind.Rtu),
    };
}

/// <summary>Parámetros de puerto serie reutilizables (maestro, esclavo, sniffer, autodetección).</summary>
public partial class SerialSettingsViewModel : ObservableObject
{
    public SerialSettingsViewModel()
    {
        _parity = SerialOptions.Parities[0];
        _stopBits = SerialOptions.StopBits[0];
        _rts = SerialOptions.RtsModes[0];
        _echo = SerialOptions.EchoModes[0];
        RefreshPorts();
    }

    public ObservableCollection<SerialPortInfo> Ports { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PortHint))] private SerialPortInfo? _selectedPort;
    [ObservableProperty] private string _portName = "COM1";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimingInfo))] private int _baudRate = 9600;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimingInfo))] private int _dataBits = 8;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimingInfo))] private Option<Parity> _parity;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimingInfo))] private Option<StopBits> _stopBits;
    [ObservableProperty] private Option<RtsMode> _rts;
    [ObservableProperty] private Option<EchoMode> _echo;
    [ObservableProperty] private bool _dtrEnable = true;
    [ObservableProperty] private double _interFrameMs;
    [ObservableProperty] private int _silenceMs;

    public string PortHint => SelectedPort?.Hint ?? "";

    public string TimingInfo
    {
        get
        {
            var s = ToSettings();
            return $"{s.BitsPerChar} bits/carácter, 1 carácter = {s.CharTimeMs:F3} ms, silencio 3.5T = {s.InterFrameMs:F2} ms";
        }
    }

    partial void OnSelectedPortChanged(SerialPortInfo? value) { if (value != null) PortName = value.PortName; }

    [RelayCommand]
    private void RefreshPorts()
    {
        var current = PortName;
        Ports.Clear();
        try { foreach (var p in SerialPortInfo.List()) Ports.Add(p); } catch { /* sin puertos */ }
        SelectedPort = Ports.FirstOrDefault(p => p.PortName == current) ?? Ports.FirstOrDefault();
    }

    public SerialSettings ToSettings() => new()
    {
        PortName = (SelectedPort?.PortName ?? PortName).Trim(),
        BaudRate = BaudRate,
        DataBits = DataBits,
        Parity = Parity.Value,
        StopBits = StopBits.Value,
        Rts = Rts.Value,
        DtrEnable = DtrEnable,
        Echo = Echo.Value,
    };

    public void Apply(int baud, Parity parity, StopBits stop, bool echo)
    {
        BaudRate = baud;
        Parity = SerialOptions.Parities.First(p => p.Value == parity);
        StopBits = SerialOptions.StopBits.First(s => s.Value == stop);
        if (echo) Echo = SerialOptions.EchoModes.First(e => e.Value == EchoMode.On);
    }

    public void CopyPortFrom(SerialSettingsViewModel other)
    {
        SelectedPort = Ports.FirstOrDefault(p => p.PortName == other.ToSettings().PortName) ?? SelectedPort;
        Rts = other.Rts;
        DtrEnable = other.DtrEnable;
    }
}
