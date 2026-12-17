namespace MbHero.Core.Protocol;

/// <summary>Construcción de PDUs de petición (maestro) y utilidades de empaquetado.</summary>
public static class PduBuilder
{
    public const int MaxReadBits = 2000;
    public const int MaxReadRegisters = 125;
    public const int MaxWriteBits = 1968;
    public const int MaxWriteRegisters = 123;

    public static ModbusPdu ReadRequest(FunctionCode fc, ushort start, ushort quantity)
    {
        int max = fc is FunctionCode.ReadCoils or FunctionCode.ReadDiscreteInputs ? MaxReadBits : MaxReadRegisters;
        if (quantity < 1 || quantity > max)
            throw new ArgumentOutOfRangeException(nameof(quantity), $"Cantidad debe estar entre 1 y {max}.");
        if (start + quantity > 0x10000)
            throw new ArgumentOutOfRangeException(nameof(start), "El rango excede la dirección 65535.");
        return new ModbusPdu(new[] { (byte)fc, Hi(start), Lo(start), Hi(quantity), Lo(quantity) });
    }

    public static ModbusPdu WriteSingleCoil(ushort address, bool value) =>
        new(new[] { (byte)FunctionCode.WriteSingleCoil, Hi(address), Lo(address), value ? (byte)0xFF : (byte)0x00, (byte)0x00 });

    public static ModbusPdu WriteSingleRegister(ushort address, ushort value) =>
        new(new[] { (byte)FunctionCode.WriteSingleRegister, Hi(address), Lo(address), Hi(value), Lo(value) });

    public static ModbusPdu WriteMultipleCoils(ushort start, IReadOnlyList<bool> values)
    {
        if (values.Count < 1 || values.Count > MaxWriteBits)
            throw new ArgumentOutOfRangeException(nameof(values), $"Cantidad debe estar entre 1 y {MaxWriteBits}.");
        var packed = PackBits(values);
        var pdu = new byte[6 + packed.Length];
        pdu[0] = (byte)FunctionCode.WriteMultipleCoils;
        pdu[1] = Hi(start); pdu[2] = Lo(start);
        pdu[3] = Hi((ushort)values.Count); pdu[4] = Lo((ushort)values.Count);
        pdu[5] = (byte)packed.Length;
        packed.CopyTo(pdu, 6);
        return new ModbusPdu(pdu);
    }

    public static ModbusPdu WriteMultipleRegisters(ushort start, IReadOnlyList<ushort> values)
    {
        if (values.Count < 1 || values.Count > MaxWriteRegisters)
            throw new ArgumentOutOfRangeException(nameof(values), $"Cantidad debe estar entre 1 y {MaxWriteRegisters}.");
        var pdu = new byte[6 + values.Count * 2];
        pdu[0] = (byte)FunctionCode.WriteMultipleRegisters;
        pdu[1] = Hi(start); pdu[2] = Lo(start);
        pdu[3] = Hi((ushort)values.Count); pdu[4] = Lo((ushort)values.Count);
        pdu[5] = (byte)(values.Count * 2);
        for (int i = 0; i < values.Count; i++)
        {
            pdu[6 + i * 2] = Hi(values[i]);
            pdu[7 + i * 2] = Lo(values[i]);
        }
        return new ModbusPdu(pdu);
    }

    public static byte[] PackBits(IReadOnlyList<bool> values)
    {
        var bytes = new byte[(values.Count + 7) / 8];
        for (int i = 0; i < values.Count; i++)
            if (values[i]) bytes[i / 8] |= (byte)(1 << (i % 8));
        return bytes;
    }

    public static bool[] UnpackBits(ReadOnlySpan<byte> data, int count)
    {
        var r = new bool[count];
        for (int i = 0; i < count; i++)
            r[i] = (data[i / 8] & (1 << (i % 8))) != 0;
        return r;
    }

    public static ushort ReadU16(ReadOnlySpan<byte> b, int offset) => (ushort)(b[offset] << 8 | b[offset + 1]);
    internal static byte Hi(ushort v) => (byte)(v >> 8);
    internal static byte Lo(ushort v) => (byte)(v & 0xFF);
}
