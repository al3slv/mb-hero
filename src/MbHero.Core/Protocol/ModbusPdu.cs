namespace MbHero.Core.Protocol;

/// <summary>
/// Protocol Data Unit: código de función + datos. Es independiente del transporte
/// (TCP usa cabecera MBAP, RTU usa dirección + CRC).
/// </summary>
public sealed class ModbusPdu
{
    public ModbusPdu(byte[] bytes)
    {
        if (bytes is null || bytes.Length < 1) throw new ArgumentException("PDU vacía.", nameof(bytes));
        Bytes = bytes;
    }

    public byte[] Bytes { get; }
    public byte RawFunctionCode => Bytes[0];
    public byte FunctionCode => (byte)(Bytes[0] & 0x7F);
    public bool IsException => (Bytes[0] & 0x80) != 0;
    public byte ExceptionCode => IsException && Bytes.Length > 1 ? Bytes[1] : (byte)0;
    public ReadOnlySpan<byte> Data => Bytes.AsSpan(1);

    public static ModbusPdu Exception(byte functionCode, ExceptionCode code) =>
        new(new[] { (byte)(functionCode | 0x80), (byte)code });

    public override string ToString() => Hex.ToHex(Bytes);
}
