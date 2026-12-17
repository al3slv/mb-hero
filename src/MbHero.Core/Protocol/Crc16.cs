namespace MbHero.Core.Protocol;

/// <summary>CRC-16/MODBUS (polinomio 0xA001, inicial 0xFFFF). Se transmite low byte primero.</summary>
public static class Crc16
{
    private static readonly ushort[] Table = BuildTable();

    private static ushort[] BuildTable()
    {
        var t = new ushort[256];
        for (int i = 0; i < 256; i++)
        {
            ushort crc = (ushort)i;
            for (int b = 0; b < 8; b++)
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
            t[i] = crc;
        }
        return t;
    }

    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
            crc = (ushort)((crc >> 8) ^ Table[(crc ^ b) & 0xFF]);
        return crc;
    }

    /// <summary>Verifica una trama RTU completa (incluye los 2 bytes de CRC al final).</summary>
    public static bool Check(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3) return false;
        ushort expected = Compute(frame[..^2]);
        ushort actual = (ushort)(frame[^2] | (frame[^1] << 8));
        return expected == actual;
    }

    public static byte[] Append(ReadOnlySpan<byte> data)
    {
        var crc = Compute(data);
        var r = new byte[data.Length + 2];
        data.CopyTo(r);
        r[^2] = (byte)(crc & 0xFF);
        r[^1] = (byte)(crc >> 8);
        return r;
    }
}
