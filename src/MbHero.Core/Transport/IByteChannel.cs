namespace MbHero.Core.Transport;

/// <summary>
/// Canal de bytes crudo (puerto serie, socket TCP o memoria). Sobre él se montan
/// el maestro RTU, el esclavo RTU y el sniffer.
/// </summary>
public interface IByteChannel : IAsyncDisposable
{
    string Name { get; }
    bool IsOpen { get; }
    /// <summary>Duración de un carácter en ms (11 bits / baudios). 0 en canales sin temporización (TCP).</summary>
    double CharTimeMs { get; }
    Task OpenAsync(CancellationToken ct = default);
    Task CloseAsync();
    /// <summary>Escribe la trama completa (gestiona RTS en serie) y espera a que salga del puerto.</summary>
    Task WriteAsync(byte[] data, CancellationToken ct = default);
    /// <summary>Espera hasta <paramref name="timeoutMs"/> a que haya datos. Devuelve 0 si no llegó nada.</summary>
    Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken ct = default);
    /// <summary>Lee y devuelve lo que haya pendiente en el buffer de entrada, sin esperar.</summary>
    byte[] DrainInput();
}
