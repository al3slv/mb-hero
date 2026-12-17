namespace MbHero.Core.Protocol;

/// <summary>Cálculo de longitudes de trama RTU a partir de los primeros bytes (dirección + función ...).</summary>
public static class RtuFraming
{
    /// <summary>
    /// Longitud total esperada de una RESPUESTA. -1 = faltan bytes para saberlo; 0 = desconocida (usar silencio).
    /// </summary>
    public static int ResponseLength(IReadOnlyList<byte> b)
    {
        if (b.Count < 2) return -1;
        byte fc = b[1];
        if ((fc & 0x80) != 0) return 5;
        switch (fc)
        {
            case 0x01: case 0x02: case 0x03: case 0x04: case 0x0C: case 0x11: case 0x17:
                return b.Count < 3 ? -1 : 3 + b[2] + 2;
            case 0x05: case 0x06: case 0x08: case 0x0B: case 0x0F: case 0x10:
                return 8;
            case 0x07: return 5;
            case 0x16: return 10;
            default: return 0;
        }
    }

    /// <summary>Longitud total esperada de una PETICIÓN. -1 = faltan bytes; 0 = desconocida.</summary>
    public static int RequestLength(IReadOnlyList<byte> b)
    {
        if (b.Count < 2) return -1;
        switch (b[1])
        {
            case 0x01: case 0x02: case 0x03: case 0x04: case 0x05: case 0x06: case 0x08:
                return 8;
            case 0x07: case 0x0B: case 0x0C: case 0x11:
                return 4;
            case 0x0F: case 0x10:
                return b.Count < 7 ? -1 : 7 + b[6] + 2;
            case 0x16: return 10;
            case 0x17:
                return b.Count < 11 ? -1 : 11 + b[10] + 2;
            default: return 0;
        }
    }

    private static bool PlausibleFc(byte fc) => (fc & 0x7F) is >= 1 and <= 0x2B;

    /// <summary>
    /// Separa un bloque de bytes capturados en tramas con CRC válido. Útil cuando el conversor USB
    /// entrega petición y respuesta juntas, o hay basura en la línea. Devuelve (trama, crcOk).
    /// </summary>
    public static List<(byte[] Frame, bool CrcOk)> Split(byte[] data)
    {
        var result = new List<(byte[], bool)>();
        int i = 0, junkStart = -1;
        while (i < data.Length)
        {
            int len = FindFrameAt(data, i);
            if (len > 0)
            {
                if (junkStart >= 0) { result.Add((data[junkStart..i], false)); junkStart = -1; }
                result.Add((data[i..(i + len)], true));
                i += len;
            }
            else
            {
                if (junkStart < 0) junkStart = i;
                i++;
            }
        }
        if (junkStart >= 0) result.Add((data[junkStart..], false));
        return result;
    }

    private static int FindFrameAt(byte[] d, int i)
    {
        int remaining = d.Length - i;
        if (remaining < 4 || !PlausibleFc(d[i + 1])) return 0;
        var view = new ArraySegment<byte>(d, i, remaining);
        // Primero longitudes esperadas por protocolo (petición o respuesta), luego cualquier CRC válido.
        foreach (var len in new[] { RequestLength(view), ResponseLength(view) })
            if (len >= 4 && len <= remaining && Crc16.Check(d.AsSpan(i, len))) return len;
        for (int len = 4; len <= Math.Min(remaining, 256); len++)
            if (Crc16.Check(d.AsSpan(i, len))) return len;
        return 0;
    }
}
