using System.Text;

namespace MbHero.Core.Protocol;

/// <summary>
/// Orden de palabras/bytes para valores de 32 bits. ABCD = big-endian (estándar Modbus),
/// CDAB = palabras invertidas (muy común en PLCs), BADC = bytes invertidos, DCBA = little-endian.
/// </summary>
public enum WordOrder { ABCD, CDAB, BADC, DCBA }

public enum DataFormat { Unsigned16, Signed16, Hex16, Binary16, Unsigned32, Signed32, Float32, Ascii }

public static class DataConverter
{
    public static uint Combine32(ushort first, ushort second, WordOrder order)
    {
        byte a = (byte)(first >> 8), b = (byte)first, c = (byte)(second >> 8), d = (byte)second;
        return order switch
        {
            WordOrder.ABCD => (uint)(a << 24 | b << 16 | c << 8 | d),
            WordOrder.CDAB => (uint)(c << 24 | d << 16 | a << 8 | b),
            WordOrder.BADC => (uint)(b << 24 | a << 16 | d << 8 | c),
            WordOrder.DCBA => (uint)(d << 24 | c << 16 | b << 8 | a),
            _ => throw new ArgumentOutOfRangeException(nameof(order)),
        };
    }

    public static (ushort First, ushort Second) Split32(uint value, WordOrder order)
    {
        byte a = (byte)(value >> 24), b = (byte)(value >> 16), c = (byte)(value >> 8), d = (byte)value;
        return order switch
        {
            WordOrder.ABCD => ((ushort)(a << 8 | b), (ushort)(c << 8 | d)),
            WordOrder.CDAB => ((ushort)(c << 8 | d), (ushort)(a << 8 | b)),
            WordOrder.BADC => ((ushort)(b << 8 | a), (ushort)(d << 8 | c)),
            WordOrder.DCBA => ((ushort)(d << 8 | c), (ushort)(b << 8 | a)),
            _ => throw new ArgumentOutOfRangeException(nameof(order)),
        };
    }

    public static float ToFloat(ushort first, ushort second, WordOrder order) =>
        BitConverter.Int32BitsToSingle((int)Combine32(first, second, order));

    public static (ushort, ushort) FromFloat(float value, WordOrder order) =>
        Split32((uint)BitConverter.SingleToInt32Bits(value), order);

    public static bool Is32Bit(DataFormat f) => f is DataFormat.Unsigned32 or DataFormat.Signed32 or DataFormat.Float32;

    /// <summary>Formatea un registro (o par de registros para formatos de 32 bits).</summary>
    public static string Format(ushort reg, ushort next, DataFormat format, WordOrder order) => format switch
    {
        DataFormat.Unsigned16 => reg.ToString(),
        DataFormat.Signed16 => ((short)reg).ToString(),
        DataFormat.Hex16 => "0x" + reg.ToString("X4"),
        DataFormat.Binary16 => Convert.ToString(reg, 2).PadLeft(16, '0').Insert(8, " "),
        DataFormat.Unsigned32 => Combine32(reg, next, order).ToString(),
        DataFormat.Signed32 => ((int)Combine32(reg, next, order)).ToString(),
        DataFormat.Float32 => ToFloat(reg, next, order).ToString("G7", System.Globalization.CultureInfo.InvariantCulture),
        DataFormat.Ascii => AsciiOf(reg),
        _ => reg.ToString(),
    };

    private static string AsciiOf(ushort reg)
    {
        static char C(byte b) => b is >= 0x20 and < 0x7F ? (char)b : '.';
        return new string(new[] { C((byte)(reg >> 8)), C((byte)reg) });
    }

    /// <summary>Convierte texto del usuario a uno o dos registros según el formato.</summary>
    public static ushort[] Parse(string text, DataFormat format, WordOrder order)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        text = text.Trim();
        switch (format)
        {
            case DataFormat.Unsigned16: return new[] { ushort.Parse(text, inv) };
            case DataFormat.Signed16: return new[] { unchecked((ushort)short.Parse(text, inv)) };
            case DataFormat.Hex16:
                return new[] { Convert.ToUInt16(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text, 16) };
            case DataFormat.Binary16: return new[] { Convert.ToUInt16(text.Replace(" ", ""), 2) };
            case DataFormat.Unsigned32: { var (x, y) = Split32(uint.Parse(text, inv), order); return new[] { x, y }; }
            case DataFormat.Signed32: { var (x, y) = Split32(unchecked((uint)int.Parse(text, inv)), order); return new[] { x, y }; }
            case DataFormat.Float32: { var (x, y) = FromFloat(float.Parse(text.Replace(',', '.'), inv), order); return new[] { x, y }; }
            case DataFormat.Ascii:
            {
                var bytes = Encoding.ASCII.GetBytes(text.Length >= 2 ? text[..2] : text.PadRight(2));
                return new[] { (ushort)(bytes[0] << 8 | bytes[1]) };
            }
            default: throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    /// <summary>Valor numérico del registro según formato (null para formatos de texto: hex, binario, ASCII se toman como sin signo).</summary>
    public static double ToNumber(ushort reg, ushort next, DataFormat format, WordOrder order) => format switch
    {
        DataFormat.Signed16 => (short)reg,
        DataFormat.Unsigned32 => Combine32(reg, next, order),
        DataFormat.Signed32 => (int)Combine32(reg, next, order),
        DataFormat.Float32 => ToFloat(reg, next, order),
        _ => reg,
    };

    /// <summary>Convierte un valor de ingeniería a registros: raw = (valor - offset) / escala.</summary>
    public static ushort[] FromEngineering(double value, double scale, double offset, DataFormat format, WordOrder order)
    {
        if (scale == 0) throw new ArgumentException("La escala no puede ser 0.");
        double raw = (value - offset) / scale;
        switch (format)
        {
            case DataFormat.Float32: { var (a, b) = FromFloat((float)raw, order); return new[] { a, b }; }
            case DataFormat.Signed16:
                return new[] { unchecked((ushort)checked((short)Math.Round(raw))) };
            case DataFormat.Unsigned32: { var (a, b) = Split32(checked((uint)Math.Round(raw)), order); return new[] { a, b }; }
            case DataFormat.Signed32: { var (a, b) = Split32(unchecked((uint)checked((int)Math.Round(raw))), order); return new[] { a, b }; }
            default:
                return new[] { checked((ushort)Math.Round(raw)) };
        }
    }
}
