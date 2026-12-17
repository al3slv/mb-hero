using System.IO.Ports;
using System.Text.RegularExpressions;

namespace MbHero.Core.Serial;

/// <summary>Puerto COM detectado con información del chip del conversor USB.</summary>
public sealed record SerialPortInfo(string PortName, string Description, string Chip, string Hint)
{
    public string Display => string.IsNullOrEmpty(Description) ? PortName : $"{PortName} - {Description}";
    public override string ToString() => Display;

    public static IReadOnlyList<SerialPortInfo> List()
    {
        var names = SerialPort.GetPortNames().Distinct().ToList();
        var details = new Dictionary<string, (string Name, string DeviceId, string Mfr)>(StringComparer.OrdinalIgnoreCase);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT Name, DeviceID, Manufacturer FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");
                foreach (var o in searcher.Get())
                {
                    var name = o["Name"]?.ToString() ?? "";
                    var m = Regex.Match(name, @"\((COM\d+)\)");
                    if (!m.Success) continue;
                    details[m.Groups[1].Value] = (name, o["DeviceID"]?.ToString() ?? "", o["Manufacturer"]?.ToString() ?? "");
                    if (!names.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) names.Add(m.Groups[1].Value);
                }
            }
            catch { /* WMI no disponible: se listan solo los nombres */ }
        }

        return names
            .OrderBy(n => int.TryParse(Regex.Match(n, @"\d+").Value, out var x) ? x : 0)
            .Select(n =>
            {
                if (!details.TryGetValue(n, out var d)) return new SerialPortInfo(n, "", "", "");
                var (chip, hint) = Identify(d.DeviceId, d.Name, d.Mfr);
                var desc = Regex.Replace(d.Name, @"\s*\(COM\d+\)", "");
                return new SerialPortInfo(n, chip.Length > 0 && !desc.Contains(chip, StringComparison.OrdinalIgnoreCase) ? $"{desc} [{chip}]" : desc, chip, hint);
            })
            .ToList();
    }

    public static (string Chip, string Hint) Identify(string deviceId, string name, string manufacturer)
    {
        var vid = Regex.Match(deviceId, @"VID_([0-9A-F]{4})", RegexOptions.IgnoreCase).Groups[1].Value.ToUpperInvariant();
        var pid = Regex.Match(deviceId, @"PID_([0-9A-F]{4})", RegexOptions.IgnoreCase).Groups[1].Value.ToUpperInvariant();
        return vid switch
        {
            "0403" => ("FTDI", "Chip FTDI: buena opción. Para mejores tiempos, bajar 'Latency Timer' a 1 ms en Administrador de dispositivos > Puerto > Configuración avanzada."),
            "1A86" => (pid is "55D3" or "55D4" ? "WCH CH343" : "WCH CH340/CH341", "Chip WCH (CH34x): económico. Si hay errores intermitentes, actualizar driver o usar un conversor FTDI aislado."),
            "10C4" => ("Silicon Labs CP210x", "Chip CP210x: buena estabilidad en general."),
            "067B" => ("Prolific PL2303", "Chip Prolific: existen muchas copias falsas que fallan con drivers nuevos. Si el puerto muestra error de código 10, cambiar de conversor."),
            "110A" => ("Moxa UPort", "Conversor Moxa: configure el modo RS-232/422/485 en el driver de Moxa."),
            "0557" => ("ATEN", ""),
            "2341" or "2A03" => ("Arduino", ""),
            _ when name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) => ("Bluetooth", "Puerto Bluetooth virtual: no es un conversor RS-232/485."),
            _ when deviceId.StartsWith("ACPI", StringComparison.OrdinalIgnoreCase) => ("Puerto nativo", "Puerto serie nativo de la placa madre (RS-232)."),
            _ => (manufacturer, ""),
        };
    }
}
