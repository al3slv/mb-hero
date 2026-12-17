using System.Globalization;
using System.Text;

namespace MbHero.Core.Protocol;

public static class Hex
{
    public static string ToHex(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length * 3);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(data[i].ToString("X2"));
        }
        return sb.ToString();
    }

    /// <summary>Acepta "01 03 00 00", "0103 0000", "0x01,0x03", etc.</summary>
    public static byte[] Parse(string text)
    {
        var clean = new StringBuilder();
        var tokens = text.Replace(",", " ").Replace(";", " ").Replace("-", " ")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        foreach (var t in tokens)
        {
            var tok = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? t[2..] : t;
            if (tok.Length % 2 == 1) tok = "0" + tok;
            clean.Append(tok);
        }
        var s = clean.ToString();
        var result = new byte[s.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            if (!byte.TryParse(s.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result[i]))
                throw new FormatException($"Carácter hexadecimal inválido cerca de '{s.Substring(i * 2, 2)}'.");
        }
        return result;
    }
}
