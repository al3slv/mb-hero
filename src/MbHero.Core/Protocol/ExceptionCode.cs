namespace MbHero.Core.Protocol;

/// <summary>Códigos de excepción Modbus.</summary>
public enum ExceptionCode : byte
{
    IllegalFunction = 0x01,
    IllegalDataAddress = 0x02,
    IllegalDataValue = 0x03,
    ServerDeviceFailure = 0x04,
    Acknowledge = 0x05,
    ServerDeviceBusy = 0x06,
    MemoryParityError = 0x08,
    GatewayPathUnavailable = 0x0A,
    GatewayTargetFailedToRespond = 0x0B,
}

public static class ExceptionCodeInfo
{
    public static string Describe(byte code) => code switch
    {
        0x01 => "01 Función ilegal: el esclavo no soporta este código de función.",
        0x02 => "02 Dirección ilegal: el rango de direcciones no existe en el esclavo (revisar offset 0/1 base).",
        0x03 => "03 Valor ilegal: cantidad o valor fuera de rango.",
        0x04 => "04 Falla del dispositivo esclavo.",
        0x05 => "05 Reconocido: el esclavo procesa una operación larga.",
        0x06 => "06 Esclavo ocupado: reintentar más tarde.",
        0x08 => "08 Error de paridad de memoria.",
        0x0A => "0A Gateway: ruta no disponible (Unit ID sin destino configurado).",
        0x0B => "0B Gateway: el dispositivo destino no respondió (revisar bus serie detrás del gateway).",
        _ => $"{code:X2} Código de excepción desconocido.",
    };
}
