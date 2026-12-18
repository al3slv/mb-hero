using System.Globalization;
using System.Text.Json;
using MbHero.Core.Profiles;
using MbHero.Core.Protocol;

namespace MbHero.Core.Slave;

/// <summary>
/// Un equipo simulado: memoria propia, Unit ID(s) y opcionalmente un mapa Modbus
/// con valores iniciales y comportamiento (rampa, seno, aleatorio...).
/// </summary>
public sealed class SimulatedSlave
{
    public SimulatedSlave()
    {
        Store = new DataStore();
        Processor = new SlaveProcessor(Store);
    }

    public string Name { get; set; } = "Equipo";
    /// <summary>"1", "1,2", "1-5" o "*" (todos los IDs libres).</summary>
    public string UnitIds { get; set; } = "1";
    public bool Enabled { get; set; } = true;
    public DataStore Store { get; }
    public SlaveProcessor Processor { get; }
    public List<MapEntry> Map { get; private set; } = new();
    public WordOrder DefaultOrder { get; set; } = WordOrder.ABCD;

    private bool _onlyMapped;
    /// <summary>Solo responden las direcciones del mapa (el resto da excepción 02). Útil para probar el escáner.</summary>
    public bool OnlyMapped
    {
        get => _onlyMapped;
        set { _onlyMapped = value; ApplyValidMap(); }
    }

    public IReadOnlyCollection<byte> ParsedIds() => ParseUnitIds(UnitIds).ToList();

    /// <summary>"1", "1,2,5", "1-10" o "*" (todos).</summary>
    public static IEnumerable<byte> ParseUnitIds(string text)
    {
        text = (text ?? "").Trim();
        if (text is "" or "*") yield break;
        foreach (var part in text.Split(',', ';', ' ').Where(p => p.Length > 0))
        {
            var range = part.Split('-');
            int a = int.Parse(range[0]), b = range.Length > 1 ? int.Parse(range[1]) : a;
            if (a < 0 || b > 255 || a > b) throw new FormatException($"Rango de Unit ID inválido: {part}");
            for (int i = a; i <= b; i++) yield return (byte)i;
        }
    }

    public void LoadMap(IEnumerable<MapEntry> entries)
    {
        Map = entries.ToList();
        ApplyInitialValues();
        ApplyValidMap();
    }

    /// <summary>Agrega, reemplaza (old != null) o quita (updated == null) una entrada del mapa.</summary>
    public void SetEntry(MapEntry? old, MapEntry? updated)
    {
        var list = Map.ToList();
        int i = old == null ? -1 : list.IndexOf(old);
        if (i >= 0) { if (updated == null) list.RemoveAt(i); else list[i] = updated; }
        else if (updated != null) list.Add(updated);
        Map = list.OrderBy(e => e.Area).ThenBy(e => e.Address).ToList();
        ApplyValidMap();
    }

    public MapEntry? FindEntry(DataArea area, int address) =>
        Map.FirstOrDefault(e => e.Area == area && address >= e.Address && address < e.Address + e.Width);

    private void ApplyValidMap()
    {
        Processor.ValidMap.Clear();
        if (!_onlyMapped || Map.Count == 0) return;
        foreach (var area in Enum.GetValues<DataArea>())
            Processor.ValidMap.SetRanges(area, Map.Where(e => e.Area == area).Select(e => (e.Address, e.Address + e.Width - 1)));
    }

    /// <summary>Escribe en memoria el valor inicial de cada entrada del mapa. Devuelve las advertencias.</summary>
    public List<string> ApplyInitialValues()
    {
        var warnings = new List<string>();
        foreach (var e in Map)
        {
            if (e.Value.Trim().Length == 0) continue;
            try { WriteValue(e, e.Value); }
            catch (Exception ex) { warnings.Add($"{e.Label} ({e.Address}): valor '{e.Value}' inválido ({ex.Message})."); }
        }
        return warnings;
    }

    /// <summary>Escribe un valor de ingeniería (o texto para ASCII) en la dirección de la entrada.</summary>
    public void WriteValue(MapEntry e, string text)
    {
        text = text.Trim();
        if (e.Area is DataArea.Coils or DataArea.DiscreteInputs)
        {
            bool on = text.ToLowerInvariant() is "1" or "true" or "on" or "si" or "sí" or "yes" or "verdadero";
            Store.WriteBits(e.Area, e.Address, new[] { on });
            return;
        }
        var order = e.WordOrder ?? DefaultOrder;
        ushort[] regs = e.Format is DataFormat.Ascii or DataFormat.Hex16 or DataFormat.Binary16
            ? DataConverter.Parse(text, e.Format, order)
            : DataConverter.FromEngineering(double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture), e.Scale, e.Offset, e.Format, order);
        Store.WriteRegisters(e.Area, e.Address, regs);
    }

    public void WriteNumber(MapEntry e, double value)
    {
        if (e.Area is DataArea.Coils or DataArea.DiscreteInputs) { Store.WriteBits(e.Area, e.Address, new[] { value >= 0.5 }); return; }
        var regs = DataConverter.FromEngineering(Clamp(e, value), e.Scale, e.Offset, e.Format, e.WordOrder ?? DefaultOrder);
        Store.WriteRegisters(e.Area, e.Address, regs);
    }

    /// <summary>Lee el valor actual de la entrada en unidades de ingeniería.</summary>
    public string ReadValue(MapEntry e)
    {
        if (e.Area is DataArea.Coils or DataArea.DiscreteInputs) return Store.ReadBits(e.Area, e.Address, 1)[0] ? "1" : "0";
        var regs = Store.ReadRegisters(e.Area, e.Address, Math.Min(2, DataStore.Size - e.Address));
        var order = e.WordOrder ?? DefaultOrder;
        ushort next = regs.Length > 1 ? regs[1] : (ushort)0;
        if (e.Format is DataFormat.Ascii or DataFormat.Hex16 or DataFormat.Binary16) return DataConverter.Format(regs[0], next, e.Format, order);
        double v = DataConverter.ToNumber(regs[0], next, e.Format, order) * e.Scale + e.Offset;
        return e.Decimals >= 0 ? v.ToString("F" + e.Decimals, CultureInfo.InvariantCulture) : Math.Round(v, 6).ToString(CultureInfo.InvariantCulture);
    }

    private static double Clamp(MapEntry e, double v)
    {
        double raw = (v - e.Offset) / e.Scale;
        double min = e.Format switch { DataFormat.Signed16 => short.MinValue, DataFormat.Signed32 => int.MinValue, DataFormat.Float32 => double.MinValue, _ => 0 };
        double max = e.Format switch { DataFormat.Signed16 => short.MaxValue, DataFormat.Signed32 => int.MaxValue, DataFormat.Unsigned32 => uint.MaxValue, DataFormat.Float32 => double.MaxValue, _ => ushort.MaxValue };
        raw = Math.Clamp(raw, min, max);
        return raw * e.Scale + e.Offset;
    }

    /// <summary>Avanza la simulación al instante t (segundos desde el inicio).</summary>
    public void Step(double t, Random? rnd = null)
    {
        foreach (var e in Map)
        {
            var p = SimPattern.Parse(e.Sim);
            if (p == null) continue;
            WriteNumber(e, p.Evaluate(t, rnd ?? Random.Shared));
        }
    }

    /// <summary>Copia los valores actuales de memoria a "Valor" (para guardar el estado del equipo).</summary>
    public void CaptureValues()
    {
        Map = Map.Select(e => string.IsNullOrWhiteSpace(e.Sim) ? e with { Value = ReadValue(e) } : e).ToList();
    }
}

/// <summary>Comportamiento de un valor simulado. Texto: "rampa 0 100 60", "seno 0 100 60", "aleatorio 0 100", "contador", "alternar 5".</summary>
public sealed class SimPattern
{
    public enum Kind { Ramp, Sine, Random, Counter, Toggle, Triangle }
    public Kind Type { get; private init; }
    public double Min { get; private init; }
    public double Max { get; private init; } = 100;
    public double Period { get; private init; } = 60;

    public static SimPattern? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().ToLowerInvariant().Split(new[] { ' ', ';', '/' }, StringSplitOptions.RemoveEmptyEntries);
        Kind? kind = parts[0] switch
        {
            "rampa" or "ramp" or "sierra" or "sawtooth" => Kind.Ramp,
            "seno" or "sine" or "sin" or "senoidal" => Kind.Sine,
            "aleatorio" or "random" or "rand" or "ruido" or "noise" => Kind.Random,
            "contador" or "counter" or "count" => Kind.Counter,
            "alternar" or "toggle" or "pulso" or "blink" or "parpadeo" => Kind.Toggle,
            "triangulo" or "triángulo" or "triangle" => Kind.Triangle,
            _ => null,
        };
        if (kind == null) return null;
        var nums = parts.Skip(1).Select(p => double.TryParse(p.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN)
            .Where(v => !double.IsNaN(v)).ToArray();
        return kind switch
        {
            Kind.Toggle => new SimPattern { Type = Kind.Toggle, Period = nums.Length > 0 && nums[0] > 0 ? nums[0] : 1 },
            Kind.Counter => new SimPattern { Type = Kind.Counter, Min = nums.ElementAtOrDefault(0), Max = nums.Length > 1 ? nums[1] : 65535, Period = nums.Length > 2 && nums[2] > 0 ? nums[2] : 1 },
            _ => new SimPattern
            {
                Type = kind.Value,
                Min = nums.ElementAtOrDefault(0),
                Max = nums.Length > 1 ? nums[1] : 100,
                Period = nums.Length > 2 && nums[2] > 0 ? nums[2] : 60,
            },
        };
    }

    public double Evaluate(double t, Random rnd)
    {
        double span = Max - Min;
        double phase = Period > 0 ? (t % Period) / Period : 0;
        return Type switch
        {
            Kind.Ramp => Min + span * phase,
            Kind.Triangle => Min + span * (phase < 0.5 ? phase * 2 : 2 - phase * 2),
            Kind.Sine => Min + span * (0.5 + 0.5 * Math.Sin(2 * Math.PI * phase)),
            Kind.Random => Min + span * rnd.NextDouble(),
            Kind.Counter => Min + Math.Floor(t / Period) % Math.Max(1, span + 1),
            Kind.Toggle => Math.Floor(t / Period) % 2,
            _ => Min,
        };
    }
}

/// <summary>Archivo de simulación (.mbsim): uno o varios equipos con su mapa, para compartir.</summary>
public sealed class SimulationFile
{
    public int Version { get; set; } = 1;
    public string Description { get; set; } = "";
    public List<SimulatedSlaveFile> Slaves { get; set; } = new();

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, DeviceProfile.Json));
    public static SimulationFile Load(string path) =>
        JsonSerializer.Deserialize<SimulationFile>(File.ReadAllText(path), DeviceProfile.Json) ?? throw new FormatException("Archivo de simulación vacío.");

    public static SimulatedSlaveFile From(SimulatedSlave s)
    {
        s.CaptureValues();
        return new SimulatedSlaveFile
        {
            Name = s.Name, UnitIds = s.UnitIds, Enabled = s.Enabled, OnlyMapped = s.OnlyMapped,
            ResponseDelayMs = s.Processor.ResponseDelayMs, SilentOnInvalid = s.Processor.SilentOnInvalidAddress, Map = s.Map.ToList(),
        };
    }

    public static SimulatedSlave ToSlave(SimulatedSlaveFile f)
    {
        var s = new SimulatedSlave { Name = f.Name, UnitIds = f.UnitIds, Enabled = f.Enabled };
        s.Processor.ResponseDelayMs = f.ResponseDelayMs;
        s.Processor.SilentOnInvalidAddress = f.SilentOnInvalid;
        s.LoadMap(f.Map);
        s.OnlyMapped = f.OnlyMapped;
        return s;
    }
}

public sealed class SimulatedSlaveFile
{
    public string Name { get; set; } = "Equipo";
    public string UnitIds { get; set; } = "1";
    public bool Enabled { get; set; } = true;
    public bool OnlyMapped { get; set; }
    public int ResponseDelayMs { get; set; }
    public bool SilentOnInvalid { get; set; }
    public List<MapEntry> Map { get; set; } = new();
}
