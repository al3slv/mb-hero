using MbHero.Core.Protocol;

namespace MbHero.Core.Diagnostics;

public enum FrameType { Auto, Tcp, Rtu }
public enum FrameRole { Auto, Request, Response }

public sealed record FrameField(string Bytes, string Field, string Meaning);

public sealed class FrameAnalysis
{
    public FrameType DetectedType { get; init; }
    public FrameRole DetectedRole { get; set; }
    public List<FrameField> Fields { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Decodifica una trama Modbus (TCP o RTU) campo por campo, para diagnóstico.</summary>
public static class FrameAnalyzer
{
    public static FrameAnalysis Analyze(byte[] frame, FrameType type = FrameType.Auto, FrameRole role = FrameRole.Auto)
    {
        if (type == FrameType.Auto) type = DetectType(frame);
        var a = new FrameAnalysis { DetectedType = type };
        if (frame.Length < 2) { a.Errors.Add("Trama demasiado corta."); return a; }

        byte[] pdu;
        if (type == FrameType.Tcp)
        {
            if (frame.Length < 8) { a.Errors.Add("Trama TCP debe tener al menos 8 bytes (MBAP 7 + función)."); return a; }
            var h = MbapHeader.Parse(frame);
            a.Fields.Add(new(Hex.ToHex(frame.AsSpan(0, 2)), "Transaction ID", h.TransactionId.ToString()));
            a.Fields.Add(new(Hex.ToHex(frame.AsSpan(2, 2)), "Protocol ID", h.ProtocolId == 0 ? "0 (Modbus)" : $"{h.ProtocolId} ¡debe ser 0!"));
            if (h.ProtocolId != 0) a.Errors.Add("Protocol ID distinto de 0.");
            a.Fields.Add(new(Hex.ToHex(frame.AsSpan(4, 2)), "Length", $"{h.Length} bytes siguen"));
            if (h.Length != frame.Length - 6)
                a.Errors.Add($"Length={h.Length} pero siguen {frame.Length - 6} bytes.");
            a.Fields.Add(new(frame[6].ToString("X2"), "Unit ID", h.UnitId.ToString()));
            pdu = frame[7..];
        }
        else
        {
            a.Fields.Add(new(frame[0].ToString("X2"), "Dirección esclavo", frame[0] == 0 ? "0 (broadcast)" : frame[0].ToString()));
            if (frame.Length < 4) { a.Errors.Add("Trama RTU debe tener al menos 4 bytes."); return a; }
            pdu = frame[1..^2];
        }

        DecodePdu(pdu, role, a);

        if (type == FrameType.Rtu)
        {
            var calc = Crc16.Compute(frame.AsSpan(0, frame.Length - 2));
            var got = (ushort)(frame[^2] | frame[^1] << 8);
            var ok = calc == got;
            a.Fields.Add(new(Hex.ToHex(frame.AsSpan(frame.Length - 2)), "CRC",
                ok ? $"0x{got:X4} correcto" : $"0x{got:X4} INCORRECTO (calculado {(byte)calc:X2} {(byte)(calc >> 8):X2})"));
            if (!ok) a.Errors.Add("CRC inválido: ruido en la línea, baudrate/paridad incorrectos o trama incompleta.");
        }
        return a;
    }

    public static FrameType DetectType(byte[] f)
    {
        if (f.Length >= 8 && f[2] == 0 && f[3] == 0 && (f[4] << 8 | f[5]) == f.Length - 6) return FrameType.Tcp;
        if (f.Length >= 4 && Crc16.Check(f)) return FrameType.Rtu;
        return f.Length >= 8 && f[2] == 0 && f[3] == 0 ? FrameType.Tcp : FrameType.Rtu;
    }

    private static void DecodePdu(byte[] p, FrameRole role, FrameAnalysis a)
    {
        if (p.Length == 0) { a.Errors.Add("PDU vacía."); return; }
        byte fc = p[0];
        bool isEx = (fc & 0x80) != 0;
        a.Fields.Add(new(fc.ToString("X2"), "Función",
            isEx ? $"0x{fc & 0x7F:X2} {FunctionCodeInfo.Describe(fc)} → EXCEPCIÓN" : $"0x{fc:X2} {FunctionCodeInfo.Describe(fc)}"));
        if (isEx)
        {
            a.DetectedRole = FrameRole.Response;
            if (p.Length >= 2) a.Fields.Add(new(p[1].ToString("X2"), "Código excepción", ExceptionCodeInfo.Describe(p[1])));
            else a.Errors.Add("Falta código de excepción.");
            return;
        }

        byte[] d = p[1..];
        if (role == FrameRole.Auto) role = GuessRole(fc, d);
        a.DetectedRole = role;
        string H(int o, int n) => Hex.ToHex(d.AsSpan(o, n));
        int U(int o) => d[o] << 8 | d[o + 1];

        try
        {
            switch (fc)
            {
                case 1: case 2: case 3: case 4:
                    if (role == FrameRole.Request)
                    {
                        Expect(d, 4, a);
                        a.Fields.Add(new(H(0, 2), "Dirección inicial", $"{U(0)} (0x{U(0):X4})"));
                        a.Fields.Add(new(H(2, 2), "Cantidad", U(2).ToString()));
                    }
                    else
                    {
                        a.Fields.Add(new(H(0, 1), "Byte count", d[0].ToString()));
                        if (d.Length - 1 != d[0]) a.Errors.Add($"Byte count={d[0]} pero hay {d.Length - 1} bytes de datos.");
                        if (fc <= 2)
                            for (int i = 1; i < d.Length; i++)
                                a.Fields.Add(new(H(i, 1), $"Bits {(i - 1) * 8}-{(i - 1) * 8 + 7}", Convert.ToString(d[i], 2).PadLeft(8, '0') + " (bit0 a la derecha)"));
                        else
                            for (int i = 1, n = 0; i + 1 < d.Length; i += 2, n++)
                                a.Fields.Add(new(H(i, 2), $"Registro +{n}", $"{U(i)} / {(short)U(i)} / 0x{U(i):X4}"));
                    }
                    break;
                case 5:
                    Expect(d, 4, a);
                    a.Fields.Add(new(H(0, 2), "Dirección", U(0).ToString()));
                    var v = U(2);
                    a.Fields.Add(new(H(2, 2), "Valor", v == 0xFF00 ? "ON" : v == 0 ? "OFF" : "INVÁLIDO (debe ser FF00 o 0000)"));
                    break;
                case 6:
                    Expect(d, 4, a);
                    a.Fields.Add(new(H(0, 2), "Dirección", U(0).ToString()));
                    a.Fields.Add(new(H(2, 2), "Valor", $"{U(2)} / {(short)U(2)} / 0x{U(2):X4}"));
                    break;
                case 0x0F: case 0x10:
                    a.Fields.Add(new(H(0, 2), "Dirección inicial", U(0).ToString()));
                    a.Fields.Add(new(H(2, 2), "Cantidad", U(2).ToString()));
                    if (role == FrameRole.Request)
                    {
                        a.Fields.Add(new(H(4, 1), "Byte count", d[4].ToString()));
                        if (d.Length - 5 != d[4]) a.Errors.Add($"Byte count={d[4]} pero hay {d.Length - 5} bytes.");
                        if (fc == 0x10)
                            for (int i = 5, n = 0; i + 1 < d.Length; i += 2, n++)
                                a.Fields.Add(new(H(i, 2), $"Valor +{n}", $"{U(i)} / {(short)U(i)} / 0x{U(i):X4}"));
                        else if (d.Length > 5)
                            a.Fields.Add(new(H(5, d.Length - 5), "Bits", "empaquetados, bit0 = primera bobina"));
                    }
                    else Expect(d, 4, a);
                    break;
                default:
                    if (d.Length > 0) a.Fields.Add(new(Hex.ToHex(d), "Datos", "no decodificado"));
                    break;
            }
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            a.Errors.Add("Trama truncada: faltan bytes para la función indicada.");
        }
    }

    private static FrameRole GuessRole(byte fc, ReadOnlySpan<byte> d)
    {
        switch (fc)
        {
            case 1: case 2: case 3: case 4:
                if (d.Length == 4 && d[0] != 3) return FrameRole.Request;
                return d.Length >= 1 && d[0] == d.Length - 1 ? FrameRole.Response : FrameRole.Request;
            case 0x0F: case 0x10:
                return d.Length == 4 ? FrameRole.Response : FrameRole.Request;
            default:
                return FrameRole.Request;
        }
    }

    private static void Expect(ReadOnlySpan<byte> d, int n, FrameAnalysis a)
    {
        if (d.Length != n) a.Errors.Add($"Se esperaban {n} bytes de datos, hay {d.Length}.");
    }
}
