using System.Globalization;
using System.Text;
using MbHero.Core.Protocol;
using MbHero.Core.Slave;

namespace MbHero.Core.Profiles;

/// <summary>Entrada de un mapa Modbus importado (dirección en base 0).</summary>
public sealed record MapEntry(DataArea Area, int Address, string Label, DataFormat Format, double Scale, double Offset, string Unit, int Decimals, WordOrder? WordOrder)
{
    /// <summary>Valor inicial (en unidades de ingeniería) para el esclavo simulado.</summary>
    public string Value { get; init; } = "";
    /// <summary>Comportamiento simulado: "rampa 0 100 60", "seno 0 100 60", "aleatorio 0 100", "contador", "alternar 5".</summary>
    public string Sim { get; init; } = "";

    public int Width => DataConverter.Is32Bit(Format) ? 2 : 1;
}

public sealed class ImportResult
{
    public List<MapEntry> Entries { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Importa mapas Modbus desde CSV o Excel. Reconoce columnas por nombre (español/inglés):
/// dirección, etiqueta, área/función, formato, escala, offset, unidad, decimales, orden.
/// Direcciones Modicon (40001, 30001, 400001...) se convierten solas.
/// </summary>
public static class MapImporter
{
    public static ImportResult ImportFile(string path, bool oneBased)
    {
        if (path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = File.OpenRead(path);
            return Import(XlsxReader.ReadFirstSheet(fs), oneBased);
        }
        return ImportCsv(File.ReadAllText(path, Encoding.UTF8), oneBased);
    }

    public static ImportResult ImportCsv(string text, bool oneBased)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0) return new ImportResult();
        char sep = new[] { ';', ',', '\t' }.OrderByDescending(c => lines[0].Count(x => x == c)).First();
        return Import(lines.Select(l => SplitCsv(l, sep)).ToList(), oneBased);
    }

    private static string[] SplitCsv(string line, char sep)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"') { if (quoted && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else quoted = !quoted; }
            else if (c == sep && !quoted) { result.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        result.Add(sb.ToString());
        return result.Select(s => s.Trim()).ToArray();
    }

    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["address"] = new[] { "direccion", "dirección", "address", "addr", "registro", "register", "reg", "offset modbus", "modbus address" },
        ["label"] = new[] { "etiqueta", "nombre", "descripcion", "descripción", "label", "name", "description", "parametro", "parámetro", "parameter", "variable", "tag" },
        ["area"] = new[] { "area", "área", "tipo registro", "funcion", "función", "function", "fc", "register type", "type", "tipo" },
        ["format"] = new[] { "formato", "format", "tipo dato", "tipo de dato", "data type", "datatype", "dato" },
        ["scale"] = new[] { "escala", "scale", "factor", "multiplicador", "multiplier", "gain", "ganancia" },
        ["offset"] = new[] { "offset", "desplazamiento" },
        ["unit"] = new[] { "unidad", "unidades", "unit", "units", "uom" },
        ["decimals"] = new[] { "decimales", "decimals", "precision", "precisión" },
        ["order"] = new[] { "orden", "order", "word order", "byte order", "endian", "endianness" },
        ["value"] = new[] { "valor", "value", "valor inicial", "initial value", "default", "valor por defecto", "default value" },
        ["sim"] = new[] { "simulacion", "simulación", "simulation", "sim", "comportamiento", "behavior", "behaviour" },
    };

    public static ImportResult Import(List<string[]> rows, bool oneBased)
    {
        var res = new ImportResult();
        if (rows.Count == 0) return res;
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        var col = new Dictionary<string, int>();
        // Primero coincidencias exactas, luego por prefijo (ej. "Dirección Modbus").
        foreach (var (key, names) in Aliases)
        {
            int idx = Array.FindIndex(header, h => names.Contains(h));
            if (idx >= 0 && !col.ContainsValue(idx)) col[key] = idx;
        }
        foreach (var (key, names) in Aliases.Where(a => !col.ContainsKey(a.Key)))
        {
            int idx = Array.FindIndex(header, h => !col.ContainsValue(Array.IndexOf(header, h)) && names.Any(n => n.Length > 3 && h.StartsWith(n)));
            if (idx >= 0) col[key] = idx;
        }
        if (!col.ContainsKey("address"))
            throw new FormatException("No se encontró la columna de dirección. Use encabezados como: Dirección; Etiqueta; Área; Formato; Escala; Unidad.");

        var inv = CultureInfo.InvariantCulture;
        string Cell(string[] r, string key) => col.TryGetValue(key, out var i) && i < r.Length ? r[i].Trim() : "";

        for (int n = 1; n < rows.Count; n++)
        {
            var r = rows[n];
            var addrText = Cell(r, "address");
            if (addrText.Length == 0) continue;
            try
            {
                int addr = addrText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? Convert.ToInt32(addrText[2..], 16)
                    : (int)double.Parse(addrText.Replace(',', '.'), inv);
                DataArea? area = ParseArea(Cell(r, "area"));
                if (area == null)
                {
                    // Notación Modicon: 0xxxx coils, 1xxxx DI, 3xxxx IR, 4xxxx HR (5 o 6 dígitos)
                    if (addr >= 400001 && addr <= 465536) { area = DataArea.HoldingRegisters; addr -= 400001; }
                    else if (addr >= 300001 && addr <= 365536) { area = DataArea.InputRegisters; addr -= 300001; }
                    else if (addr >= 100001 && addr <= 165536) { area = DataArea.DiscreteInputs; addr -= 100001; }
                    else if (addr >= 40001 && addr <= 49999) { area = DataArea.HoldingRegisters; addr -= 40001; }
                    else if (addr >= 30001 && addr <= 39999) { area = DataArea.InputRegisters; addr -= 30001; }
                    else if (addr >= 10001 && addr <= 19999) { area = DataArea.DiscreteInputs; addr -= 10001; }
                    else { area = DataArea.HoldingRegisters; if (oneBased) addr -= 1; }
                }
                else if (oneBased) addr -= 1;
                if (addr < 0 || addr > 65535) throw new FormatException("dirección fuera de rango");

                var fmt = ParseFormat(Cell(r, "format"), out var fmtOrder);
                double scale = TryDouble(Cell(r, "scale"), 1);
                if (scale == 0) scale = 1;
                double offset = TryDouble(Cell(r, "offset"), 0);
                int dec = int.TryParse(Cell(r, "decimals"), out var d) ? d : -1;
                var order = ParseOrder(Cell(r, "order")) ?? fmtOrder;
                if (area is DataArea.Coils or DataArea.DiscreteInputs) fmt = DataFormat.Unsigned16;
                res.Entries.Add(new MapEntry(area.Value, addr, Cell(r, "label"), fmt, scale, offset, Cell(r, "unit"), dec, order)
                {
                    Value = Cell(r, "value"),
                    Sim = Cell(r, "sim"),
                });
            }
            catch (Exception ex)
            {
                res.Warnings.Add($"Fila {n + 1}: '{addrText}' ignorada ({ex.Message}).");
            }
        }
        return res;
    }

    private static double TryDouble(string s, double def) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;

    public static DataArea? ParseArea(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace(" ", "");
        if (s.Length == 0) return null;
        if (s is "0x" or "0" or "coil" or "coils" or "bobina" or "bobinas" or "fc1" or "fc01" or "1" or "01" or "do") return DataArea.Coils;
        if (s is "1x" or "di" or "discrete" or "discreteinput" or "discreteinputs" or "inputstatus" or "entradadiscreta" or "fc2" or "fc02" or "2" or "02") return DataArea.DiscreteInputs;
        if (s is "3x" or "ir" or "input" or "inputregister" or "inputregisters" or "registrodeentrada" or "fc4" or "fc04" or "4" or "04") return DataArea.InputRegisters;
        if (s is "4x" or "hr" or "holding" or "holdingregister" or "holdingregisters" or "registro" or "fc3" or "fc03" or "3" or "03") return DataArea.HoldingRegisters;
        if (s.Contains("coil") || s.Contains("bobin")) return DataArea.Coils;
        if (s.Contains("discret")) return DataArea.DiscreteInputs;
        if (s.Contains("input") || s.Contains("entrada")) return DataArea.InputRegisters;
        if (s.Contains("holding")) return DataArea.HoldingRegisters;
        return null;
    }

    public static DataFormat ParseFormat(string s, out WordOrder? order)
    {
        order = null;
        s = s.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "");
        if (s.EndsWith("swap") || s.EndsWith("cdab")) order = WordOrder.CDAB;
        return s switch
        {
            "" => DataFormat.Unsigned16,
            _ when s.StartsWith("unsigned32") => DataFormat.Unsigned32,
            _ when s.StartsWith("signed32") => DataFormat.Signed32,
            _ when s.StartsWith("signed16") => DataFormat.Signed16,
            _ when s.StartsWith("unsigned16") => DataFormat.Unsigned16,
            _ when s.StartsWith("float") || s.StartsWith("real") || s == "f32" || s.StartsWith("ieee") => DataFormat.Float32,
            _ when s.StartsWith("uint32") || s.StartsWith("u32") || s.StartsWith("udint") || s.StartsWith("dword") || s.StartsWith("ulong") => DataFormat.Unsigned32,
            _ when s.StartsWith("int32") || s.StartsWith("s32") || s.StartsWith("dint") || s.StartsWith("long") || s.StartsWith("i32") => DataFormat.Signed32,
            _ when s.StartsWith("int16") || s.StartsWith("s16") || s.StartsWith("i16") || s is "int" or "short" or "signed" or "sint" => DataFormat.Signed16,
            _ when s.StartsWith("hex") => DataFormat.Hex16,
            _ when s.StartsWith("bin") || s.StartsWith("bit") => DataFormat.Binary16,
            _ when s.StartsWith("ascii") || s.StartsWith("string") || s.StartsWith("char") => DataFormat.Ascii,
            _ => DataFormat.Unsigned16,
        };
    }

    public static WordOrder? ParseOrder(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "");
        return s switch
        {
            "abcd" or "big" or "bigendian" or "msw" or "highfirst" => WordOrder.ABCD,
            "cdab" or "swap" or "wordswap" or "lsw" or "lowfirst" or "littleendianwordswap" => WordOrder.CDAB,
            "badc" or "byteswap" => WordOrder.BADC,
            "dcba" or "little" or "littleendian" => WordOrder.DCBA,
            _ => null,
        };
    }

    /// <summary>
    /// Agrupa el mapa en bloques de lectura eficientes por área: direcciones cercanas en una sola petición,
    /// respetando el máximo por petición y un hueco máximo entre direcciones.
    /// </summary>
    public static List<(DataArea Area, int Start, int Quantity, List<MapEntry> Entries)> PlanBlocks(IEnumerable<MapEntry> entries, int maxGap = 0, int maxRegisters = 100)
    {
        var result = new List<(DataArea, int, int, List<MapEntry>)>();
        foreach (var g in entries.GroupBy(e => e.Area).OrderBy(g => g.Key))
        {
            int max = g.Key is DataArea.Coils or DataArea.DiscreteInputs ? 2000 : Math.Clamp(maxRegisters, 1, 125);
            int start = -1, end = -1;
            var current = new List<MapEntry>();
            foreach (var e in g.OrderBy(e => e.Address))
            {
                int eEnd = e.Address + e.Width - 1;
                if (start >= 0 && e.Address - end - 1 <= maxGap && eEnd - start + 1 <= max)
                {
                    end = Math.Max(end, eEnd);
                    current.Add(e);
                    continue;
                }
                if (start >= 0) result.Add((g.Key, start, end - start + 1, current));
                start = e.Address; end = eEnd; current = new List<MapEntry> { e };
            }
            if (start >= 0) result.Add((g.Key, start, end - start + 1, current));
        }
        return result;
    }

    /// <summary>Exporta un mapa a CSV en el mismo formato que se importa.</summary>
    public static string ExportCsv(IEnumerable<MapEntry> entries, bool oneBased, bool withValues = false)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("Área;Dirección;Etiqueta;Formato;Orden;Escala;Offset;Unidad;Decimales" + (withValues ? ";Valor;Simulación" : "") + "\r\n");
        foreach (var e in entries)
        {
            string area = e.Area switch { DataArea.Coils => "0x", DataArea.DiscreteInputs => "1x", DataArea.InputRegisters => "3x", _ => "4x" };
            sb.Append($"{area};{e.Address + (oneBased ? 1 : 0)};\"{e.Label.Replace("\"", "\"\"")}\";{e.Format};{e.WordOrder};{e.Scale.ToString(inv)};{e.Offset.ToString(inv)};{e.Unit};{e.Decimals}");
            if (withValues) sb.Append($";\"{e.Value.Replace("\"", "\"\"")}\";\"{e.Sim.Replace("\"", "\"\"")}\"");
            sb.Append("\r\n");
        }
        return sb.ToString();
    }
}
