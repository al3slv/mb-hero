using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Transport;

namespace MbHero.App.ViewModels;

/// <summary>Herramientas: analizador de tramas, CRC, prueba de red y escaneo de Unit ID.</summary>
public partial class ToolsViewModel : ObservableObject
{
    private readonly TrafficMonitor _monitor;
    private CancellationTokenSource? _scanCts;

    private readonly MasterViewModel _masterVm;

    public ToolsViewModel(TrafficMonitor monitor, MasterViewModel masterVm) { _monitor = monitor; _masterVm = masterVm; }

    // Analizador
    public IReadOnlyList<Option<FrameType>> FrameTypes { get; } = new[]
    {
        new Option<FrameType>("Detectar automáticamente", FrameType.Auto),
        new Option<FrameType>("Modbus TCP (MBAP)", FrameType.Tcp),
        new Option<FrameType>("Modbus RTU (CRC)", FrameType.Rtu),
    };
    public IReadOnlyList<Option<FrameRole>> FrameRoles { get; } = new[]
    {
        new Option<FrameRole>("Detectar automáticamente", FrameRole.Auto),
        new Option<FrameRole>("Petición (maestro → esclavo)", FrameRole.Request),
        new Option<FrameRole>("Respuesta (esclavo → maestro)", FrameRole.Response),
    };

    [ObservableProperty] private string _frameText = "00 01 00 00 00 06 01 03 00 00 00 0A";
    [ObservableProperty] private Option<FrameType>? _selectedFrameType;
    [ObservableProperty] private Option<FrameRole>? _selectedFrameRole;
    [ObservableProperty] private string _analysisSummary = "";
    [ObservableProperty] private bool _analysisHasErrors;
    public ObservableCollection<FrameField> Fields { get; } = new();

    [RelayCommand]
    private void Analyze()
    {
        Fields.Clear();
        try
        {
            var bytes = Hex.Parse(FrameText);
            var a = FrameAnalyzer.Analyze(bytes, SelectedFrameType?.Value ?? FrameType.Auto, SelectedFrameRole?.Value ?? FrameRole.Auto);
            foreach (var f in a.Fields) Fields.Add(f);
            var head = $"{(a.DetectedType == FrameType.Tcp ? "Modbus TCP" : "Modbus RTU")}, " +
                       $"{(a.DetectedRole == FrameRole.Response ? "respuesta" : "petición")}, {bytes.Length} bytes.";
            var issues = a.Errors.Concat(a.Warnings).ToList();
            AnalysisSummary = issues.Count == 0 ? head + " Trama válida." : head + "\n" + string.Join("\n", issues.Select(i => "• " + i));
            AnalysisHasErrors = a.Errors.Count > 0;
        }
        catch (Exception ex)
        {
            AnalysisSummary = ex.Message;
            AnalysisHasErrors = true;
        }
    }

    /// <summary>Carga una trama del monitor de tráfico al analizador.</summary>
    public void LoadFrame(string hex)
    {
        FrameText = hex;
        Analyze();
    }

    // CRC
    [ObservableProperty] private string _crcInput = "01 03 00 00 00 0A";
    [ObservableProperty] private string _crcResult = "";

    [RelayCommand]
    private void ComputeCrc()
    {
        try
        {
            var data = Hex.Parse(CrcInput);
            var crc = Crc16.Compute(data);
            CrcResult = $"CRC-16/MODBUS = 0x{crc:X4}  →  se transmite: {(byte)crc:X2} {(byte)(crc >> 8):X2}\nTrama completa: {Hex.ToHex(Crc16.Append(data))}";
        }
        catch (Exception ex) { CrcResult = ex.Message; }
    }

    // Red
    [ObservableProperty] private string _netHost = "127.0.0.1";
    [ObservableProperty] private int _netPort = 502;
    [ObservableProperty] private string _netResult = "";
    [ObservableProperty] private bool _netBusy;

    [RelayCommand]
    private async Task TestNetworkAsync()
    {
        NetBusy = true;
        NetResult = "Probando...";
        var ping = await NetworkTools.PingAsync(NetHost.Trim());
        var tcp = await NetworkTools.TcpPortAsync(NetHost.Trim(), NetPort);
        var hint = (ping.Ok, tcp.Ok) switch
        {
            (true, true) => "Diagnóstico: red y puerto OK. Si Modbus falla, revisar Unit ID, direcciones y funciones soportadas.",
            (true, false) => "Diagnóstico: el equipo está en la red pero el puerto no acepta conexiones. Revisar puerto configurado, servicio Modbus habilitado o límite de conexiones del equipo.",
            (false, true) => "Diagnóstico: el puerto responde (el equipo bloquea ping, es normal).",
            _ => "Diagnóstico: sin conectividad. Revisar cable, IP/máscara del PC y del equipo (misma subred), VLAN o firewall.",
        };
        NetResult = $"{ping.Message}\n{tcp.Message}\n\n{hint}";
        NetBusy = false;
    }

    // Escaneo Unit ID
    [ObservableProperty] private int _scanFrom = 1;
    [ObservableProperty] private int _scanTo = 10;
    [ObservableProperty] private int _scanAddress;
    [ObservableProperty] private int _scanTimeoutMs = 200;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScanText))] private bool _isScanning;
    [ObservableProperty] private string _scanStatus = "";
    public string ScanText => IsScanning ? "Cancelar" : "Escanear";
    public ObservableCollection<ScanResult> ScanResults { get; } = new();

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsScanning) { _scanCts?.Cancel(); return; }
        var transport = _masterVm.Transport;
        if (transport == null || !_masterVm.IsConnected) { ScanStatus = "Conecte primero en la pestaña Maestro (TCP, RTU o RTU sobre TCP)."; return; }
        ScanResults.Clear();
        IsScanning = true;
        _scanCts = new CancellationTokenSource();
        var oldTimeout = transport.TimeoutMs;
        transport.TimeoutMs = ScanTimeoutMs;
        int found = 0;
        try
        {
            var progress = new Progress<ScanResult>(r =>
            {
                ScanResults.Add(r);
                if (r.Outcome is ScanOutcome.Responded or ScanOutcome.Exception) found++;
                ScanStatus = $"Dirección {r.UnitId}... encontrados: {found}";
            });
            await NetworkTools.ScanUnitIdsAsync(transport, (byte)Math.Clamp(ScanFrom, 0, 255), (byte)Math.Clamp(ScanTo, 0, 255),
                (ushort)Math.Clamp(ScanAddress, 0, 65535), progress, _scanCts.Token);
            ScanStatus = $"Escaneo terminado: {found} dirección(es) responden.";
        }
        catch (OperationCanceledException) { ScanStatus = "Escaneo cancelado."; }
        catch (Exception ex) { ScanStatus = ex.Message; }
        finally
        {
            transport.TimeoutMs = oldTimeout;
            IsScanning = false;
        }
    }
}
