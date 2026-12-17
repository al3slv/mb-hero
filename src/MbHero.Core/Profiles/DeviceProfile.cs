using System.Text.Json;
using System.Text.Json.Serialization;

namespace MbHero.Core.Profiles;

/// <summary>Perfil de equipo: conexión + lecturas + mapa con nombres. Se guarda como JSON (.mbhero.json).</summary>
public sealed class DeviceProfile
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "Equipo";
    public string Description { get; set; } = "";
    public ConnectionProfile Connection { get; set; } = new();
    public List<BlockProfile> Blocks { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static DeviceProfile FromJson(string json) =>
        JsonSerializer.Deserialize<DeviceProfile>(json, Json) ?? throw new FormatException("Perfil vacío o inválido.");

    public void Save(string path) => File.WriteAllText(path, ToJson());
    public static DeviceProfile Load(string path) => FromJson(File.ReadAllText(path));
}

public sealed class ConnectionProfile
{
    /// <summary>Tcp, Rtu o RtuOverTcp.</summary>
    public string Kind { get; set; } = "Tcp";
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;
    public byte UnitId { get; set; } = 1;
    public int TimeoutMs { get; set; } = 1000;
    public int Retries { get; set; }
    public int MinIntervalMs { get; set; }
    public SerialProfile Serial { get; set; } = new();
}

public sealed class SerialProfile
{
    public string Port { get; set; } = "COM1";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public string Parity { get; set; } = "None";
    public string StopBits { get; set; } = "One";
    public string Rts { get; set; } = "None";
    public string Echo { get; set; } = "Auto";
    public bool Dtr { get; set; } = true;
    public double InterFrameMs { get; set; }
    public int SilenceMs { get; set; }
}

public sealed class BlockProfile
{
    public string Name { get; set; } = "Lectura";
    /// <summary>Código de función de lectura: 1, 2, 3 o 4.</summary>
    public int Function { get; set; } = 3;
    public int Start { get; set; }
    public int Quantity { get; set; } = 10;
    public bool OneBased { get; set; }
    public int PollIntervalMs { get; set; } = 1000;
    public string Format { get; set; } = "Unsigned16";
    public string WordOrder { get; set; } = "ABCD";
    public List<RowProfile> Rows { get; set; } = new();
}

public sealed class RowProfile
{
    /// <summary>Dirección de protocolo (base 0).</summary>
    public int Address { get; set; }
    public string? Label { get; set; }
    public string? Unit { get; set; }
    public string? Format { get; set; }
    public double Scale { get; set; } = 1;
    public double Offset { get; set; }
    public int Decimals { get; set; } = -1;
    public bool Trend { get; set; }
    public bool Panel { get; set; }
    public double? GaugeMin { get; set; }
    public double? GaugeMax { get; set; }
    public double? AlarmLow { get; set; }
    public double? AlarmHigh { get; set; }
}
