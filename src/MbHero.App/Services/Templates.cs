using System.IO;
using MbHero.Core.Profiles;

namespace MbHero.App.Services;

public sealed record TemplateItem(string Name, Func<DeviceProfile> Create)
{
    public override string ToString() => Name;
}

/// <summary>Plantillas de equipos: incluidas en el programa y las que el usuario guarda en la carpeta Plantillas.</summary>
public static class Templates
{
    public static List<TemplateItem> All()
    {
        var list = new List<TemplateItem>
        {
            new("Simulador MB-Hero (prueba local)", Demo),
            new("Eastron SDM120 (medidor monofásico, RTU)", Sdm120),
        };
        try
        {
            if (Directory.Exists(AppSettings.TemplatesFolder))
                foreach (var f in Directory.GetFiles(AppSettings.TemplatesFolder, "*.json").OrderBy(f => f))
                {
                    var path = f;
                    list.Add(new TemplateItem(Path.GetFileNameWithoutExtension(f).Replace(".mbhero", ""), () => DeviceProfile.Load(path)));
                }
        }
        catch { /* carpeta inaccesible */ }
        return list;
    }

    private static DeviceProfile Demo()
    {
        var p = new DeviceProfile { Name = "Simulador MB-Hero", Description = "Conecta al esclavo simulado de la pestaña Esclavo (127.0.0.1:502, Unit ID 1)." };
        p.Blocks.Add(new BlockProfile
        {
            Name = "Holding 0-9", Function = 3, Start = 0, Quantity = 10, PollIntervalMs = 1000,
            Rows = { new RowProfile { Address = 0, Label = "Consigna", Unit = "%", Scale = 0.1, Decimals = 1, Panel = true, GaugeMax = 100 } },
        });
        p.Blocks.Add(new BlockProfile
        {
            Name = "Input 0-9", Function = 4, Start = 0, Quantity = 10, PollIntervalMs = 1000,
            Rows =
            {
                new RowProfile { Address = 0, Label = "Rampa 1", Trend = true, Panel = true, GaugeMax = 1000 },
                new RowProfile { Address = 1, Label = "Rampa 2", Trend = true },
            },
        });
        return p;
    }

    /// <summary>
    /// Eastron SDM120: registros de entrada (FC04), float IEEE 754 de 32 bits (2 registros, ABCD).
    /// Valores de fábrica: 2400 baudios, 8N1, dirección 1. Fuente: Eastron "SDM120 MODBUS Protocol".
    /// </summary>
    private static DeviceProfile Sdm120()
    {
        var p = new DeviceProfile { Name = "Eastron SDM120", Description = "Medidor de energía monofásico. Fábrica: 2400 8N1, dirección 1." };
        p.Connection.Kind = "Rtu";
        p.Connection.Serial.BaudRate = 2400;
        p.Connection.TimeoutMs = 1000;
        p.Connection.MinIntervalMs = 50;
        p.Blocks.Add(new BlockProfile
        {
            Name = "Instantáneos", Function = 4, Start = 0, Quantity = 32, Format = "Float32", PollIntervalMs = 2000,
            Rows =
            {
                new RowProfile { Address = 0x00, Label = "Tensión", Unit = "V", Decimals = 1, Trend = true, Panel = true, GaugeMin = 180, GaugeMax = 260, AlarmLow = 198, AlarmHigh = 242 },
                new RowProfile { Address = 0x06, Label = "Corriente", Unit = "A", Decimals = 2, Trend = true, Panel = true, GaugeMax = 45 },
                new RowProfile { Address = 0x0C, Label = "Potencia activa", Unit = "W", Decimals = 0, Trend = true, Panel = true, GaugeMax = 10000 },
                new RowProfile { Address = 0x12, Label = "Potencia aparente", Unit = "VA", Decimals = 0 },
                new RowProfile { Address = 0x18, Label = "Potencia reactiva", Unit = "VAr", Decimals = 0 },
                new RowProfile { Address = 0x1E, Label = "Factor de potencia", Decimals = 3 },
            },
        });
        p.Blocks.Add(new BlockProfile
        {
            Name = "Frecuencia y energía", Function = 4, Start = 0x46, Quantity = 10, Format = "Float32", PollIntervalMs = 5000,
            Rows =
            {
                new RowProfile { Address = 0x46, Label = "Frecuencia", Unit = "Hz", Decimals = 2, Panel = true, GaugeMin = 45, GaugeMax = 55 },
                new RowProfile { Address = 0x48, Label = "Energía activa importada", Unit = "kWh", Decimals = 2 },
                new RowProfile { Address = 0x4A, Label = "Energía activa exportada", Unit = "kWh", Decimals = 2 },
                new RowProfile { Address = 0x4C, Label = "Energía reactiva importada", Unit = "kvarh", Decimals = 2 },
                new RowProfile { Address = 0x4E, Label = "Energía reactiva exportada", Unit = "kvarh", Decimals = 2 },
            },
        });
        p.Blocks.Add(new BlockProfile
        {
            Name = "Energía total", Function = 4, Start = 0x156, Quantity = 4, Format = "Float32", PollIntervalMs = 10000,
            Rows =
            {
                new RowProfile { Address = 0x156, Label = "Energía activa total", Unit = "kWh", Decimals = 2, Panel = true },
                new RowProfile { Address = 0x158, Label = "Energía reactiva total", Unit = "kvarh", Decimals = 2 },
            },
        });
        return p;
    }
}
