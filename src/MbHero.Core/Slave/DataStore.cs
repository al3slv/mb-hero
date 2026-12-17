namespace MbHero.Core.Slave;

public enum DataArea { Coils, DiscreteInputs, HoldingRegisters, InputRegisters }

/// <summary>Mapa de memoria del esclavo: 65536 posiciones por área (thread-safe).</summary>
public sealed class DataStore
{
    public const int Size = 65536;
    private readonly object _lock = new();
    private readonly bool[] _coils = new bool[Size];
    private readonly bool[] _discrete = new bool[Size];
    private readonly ushort[] _holding = new ushort[Size];
    private readonly ushort[] _input = new ushort[Size];

    /// <summary>Se dispara cuando un maestro (o la UI) modifica valores.</summary>
    public event Action<DataArea, int, int>? Changed;

    public bool[] ReadBits(DataArea area, int start, int count)
    {
        lock (_lock) return Bits(area).AsSpan(start, count).ToArray();
    }

    public ushort[] ReadRegisters(DataArea area, int start, int count)
    {
        lock (_lock) return Regs(area).AsSpan(start, count).ToArray();
    }

    public void WriteBits(DataArea area, int start, IReadOnlyList<bool> values)
    {
        lock (_lock) { var a = Bits(area); for (int i = 0; i < values.Count; i++) a[start + i] = values[i]; }
        Changed?.Invoke(area, start, values.Count);
    }

    public void WriteRegisters(DataArea area, int start, IReadOnlyList<ushort> values)
    {
        lock (_lock) { var a = Regs(area); for (int i = 0; i < values.Count; i++) a[start + i] = values[i]; }
        Changed?.Invoke(area, start, values.Count);
    }

    /// <summary>Operación atómica leer-modificar-escribir (FC 0x16).</summary>
    public ushort MaskWrite(int address, ushort andMask, ushort orMask)
    {
        ushort result;
        lock (_lock)
        {
            var cur = _holding[address];
            result = (ushort)((cur & andMask) | (orMask & ~andMask));
            _holding[address] = result;
        }
        Changed?.Invoke(DataArea.HoldingRegisters, address, 1);
        return result;
    }

    private bool[] Bits(DataArea area) => area switch
    {
        DataArea.Coils => _coils,
        DataArea.DiscreteInputs => _discrete,
        _ => throw new ArgumentException("Área no es de bits.", nameof(area)),
    };

    private ushort[] Regs(DataArea area) => area switch
    {
        DataArea.HoldingRegisters => _holding,
        DataArea.InputRegisters => _input,
        _ => throw new ArgumentException("Área no es de registros.", nameof(area)),
    };
}
