namespace MbHero.Core.Protocol;

/// <summary>Valida y decodifica respuestas contra la petición que las originó.</summary>
public static class PduParser
{
    public static bool[] ParseBits(ModbusPdu request, ModbusPdu response)
    {
        EnsureMatch(request, response);
        int qty = PduBuilder.ReadU16(request.Bytes, 3);
        int expectedBytes = (qty + 7) / 8;
        var d = response.Data;
        if (d.Length < 1 || d[0] != expectedBytes || d.Length != 1 + expectedBytes)
            throw new ModbusProtocolException($"Byte count inválido: se esperaban {expectedBytes} bytes de datos, se recibió {(d.Length > 0 ? d[0] : 0)} (longitud {d.Length - 1}).");
        return PduBuilder.UnpackBits(d[1..], qty);
    }

    public static ushort[] ParseRegisters(ModbusPdu request, ModbusPdu response)
    {
        EnsureMatch(request, response);
        int qty = PduBuilder.ReadU16(request.Bytes, 3);
        var d = response.Data;
        if (d.Length < 1 || d[0] != qty * 2 || d.Length != 1 + qty * 2)
            throw new ModbusProtocolException($"Byte count inválido: se esperaban {qty * 2} bytes, se recibió {(d.Length > 0 ? d[0] : 0)} (longitud {d.Length - 1}).");
        var r = new ushort[qty];
        for (int i = 0; i < qty; i++) r[i] = PduBuilder.ReadU16(d, 1 + i * 2);
        return r;
    }

    /// <summary>Respuestas de escritura (05, 06, 0F, 10) deben hacer eco de dirección/valor o cantidad.</summary>
    public static void ValidateWriteEcho(ModbusPdu request, ModbusPdu response)
    {
        EnsureMatch(request, response);
        if (response.Bytes.Length != 5 || !response.Bytes.AsSpan(0, 5).SequenceEqual(request.Bytes.AsSpan(0, 5)))
            throw new ModbusProtocolException("La respuesta de escritura no coincide con la petición (eco inválido).");
    }

    public static void EnsureMatch(ModbusPdu request, ModbusPdu response)
    {
        if (response.IsException)
            throw new ModbusSlaveException(response.FunctionCode, response.ExceptionCode);
        if (response.FunctionCode != request.FunctionCode)
            throw new ModbusProtocolException($"Código de función de respuesta 0x{response.FunctionCode:X2} no coincide con la petición 0x{request.FunctionCode:X2}.");
    }
}

public class ModbusException : Exception
{
    public ModbusException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>El esclavo respondió con una excepción Modbus.</summary>
public sealed class ModbusSlaveException : ModbusException
{
    public ModbusSlaveException(byte functionCode, byte exceptionCode)
        : base($"Excepción del esclavo (FC 0x{functionCode:X2}): {ExceptionCodeInfo.Describe(exceptionCode)}")
    {
        FunctionCode = functionCode;
        Code = exceptionCode;
    }
    public byte FunctionCode { get; }
    public byte Code { get; }
}

/// <summary>Trama mal formada, ID de transacción incorrecto, CRC inválido, etc.</summary>
public sealed class ModbusProtocolException : ModbusException
{
    public ModbusProtocolException(string message) : base(message) { }
}

public sealed class ModbusTimeoutException : ModbusException
{
    public ModbusTimeoutException(int timeoutMs) : base($"Tiempo de espera agotado ({timeoutMs} ms) sin respuesta del esclavo.") { }
}
