namespace MbHero.Core.Protocol;

/// <summary>Cabecera MBAP de Modbus TCP (7 bytes).</summary>
public readonly record struct MbapHeader(ushort TransactionId, ushort ProtocolId, ushort Length, byte UnitId)
{
    public const int Size = 7;

    public static MbapHeader Parse(ReadOnlySpan<byte> b) => new(
        (ushort)(b[0] << 8 | b[1]),
        (ushort)(b[2] << 8 | b[3]),
        (ushort)(b[4] << 8 | b[5]),
        b[6]);

    public static byte[] BuildAdu(ushort transactionId, byte unitId, ModbusPdu pdu)
    {
        var len = (ushort)(pdu.Bytes.Length + 1);
        var adu = new byte[Size + pdu.Bytes.Length];
        adu[0] = (byte)(transactionId >> 8); adu[1] = (byte)transactionId;
        adu[2] = 0; adu[3] = 0;
        adu[4] = (byte)(len >> 8); adu[5] = (byte)len;
        adu[6] = unitId;
        pdu.Bytes.CopyTo(adu, Size);
        return adu;
    }
}

/// <summary>Trama RTU: dirección + PDU + CRC.</summary>
public static class RtuFrame
{
    public static byte[] Build(byte slaveAddress, ModbusPdu pdu)
    {
        var raw = new byte[1 + pdu.Bytes.Length];
        raw[0] = slaveAddress;
        pdu.Bytes.CopyTo(raw, 1);
        return Crc16.Append(raw);
    }
}
