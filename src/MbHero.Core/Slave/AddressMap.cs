using System.Collections;

namespace MbHero.Core.Slave;

/// <summary>Conjunto de direcciones válidas por área. Un área sin configurar acepta todas.</summary>
public sealed class AddressMap
{
    private readonly object _lock = new();
    private readonly Dictionary<DataArea, BitArray> _valid = new();

    public bool IsValid(DataArea area, int start, int count)
    {
        lock (_lock)
        {
            if (!_valid.TryGetValue(area, out var bits)) return true;
            for (int i = start; i < start + count; i++)
                if (i >= bits.Length || !bits[i]) return false;
            return true;
        }
    }

    /// <summary>"0-99, 200-249, 300" (vacío o "*" = todas válidas).</summary>
    public void SetRanges(DataArea area, string spec)
    {
        lock (_lock)
        {
            spec = spec.Trim();
            if (spec is "" or "*") { _valid.Remove(area); return; }
            var bits = new BitArray(DataStore.Size);
            foreach (var (a, b) in ParseRanges(spec))
                for (int i = a; i <= b; i++) bits[i] = true;
            _valid[area] = bits;
        }
    }

    /// <summary>Define exactamente los rangos válidos de un área (lista vacía = ninguna dirección válida).</summary>
    public void SetRanges(DataArea area, IEnumerable<(int Start, int End)> ranges)
    {
        lock (_lock)
        {
            var bits = new BitArray(DataStore.Size);
            foreach (var (a, b) in ranges)
                for (int i = Math.Max(0, a); i <= Math.Min(DataStore.Size - 1, b); i++) bits[i] = true;
            _valid[area] = bits;
        }
    }

    public void Clear() { lock (_lock) _valid.Clear(); }

    public static IEnumerable<(int Start, int End)> ParseRanges(string spec)
    {
        foreach (var part in spec.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var r = part.Split('-');
            int a = int.Parse(r[0]), b = r.Length > 1 ? int.Parse(r[1]) : a;
            if (a < 0 || b >= DataStore.Size || a > b) throw new FormatException($"Rango inválido: {part}");
            yield return (a, b);
        }
    }
}
