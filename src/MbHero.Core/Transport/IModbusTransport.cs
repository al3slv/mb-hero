using MbHero.Core.Protocol;

namespace MbHero.Core.Transport;

/// <summary>
/// Transporte de maestro: envía una PDU a un esclavo y devuelve la PDU de respuesta.
/// Implementaciones: TCP (MBAP). RTU sobre puerto serie se agrega implementando esta interfaz.
/// </summary>
public interface IModbusTransport : IAsyncDisposable
{
    string Name { get; }
    bool IsConnected { get; }
    int TimeoutMs { get; set; }
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync();

    /// <summary>Envía la petición. Con unitId de broadcast (RTU 0) puede no haber respuesta (devuelve null).</summary>
    Task<ModbusPdu?> SendAsync(byte unitId, ModbusPdu request, CancellationToken ct = default);
}
