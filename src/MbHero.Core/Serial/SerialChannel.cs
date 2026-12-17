using System.Diagnostics;
using System.IO.Ports;
using MbHero.Core.Protocol;
using MbHero.Core.Transport;

namespace MbHero.Core.Serial;

/// <summary>Puerto COM como canal de bytes, con control RTS de dirección para RS-485.</summary>
public sealed class SerialChannel : IByteChannel
{
    private SerialPort? _port;

    public SerialChannel(SerialSettings settings) => Settings = settings;

    public SerialSettings Settings { get; }
    public string Name => Settings.Describe();
    public bool IsOpen => _port?.IsOpen == true;
    public double CharTimeMs => Settings.CharTimeMs;

    public Task OpenAsync(CancellationToken ct = default)
    {
        CloseAsync();
        var p = new SerialPort(Settings.PortName, Settings.BaudRate, Settings.Parity, Settings.DataBits, Settings.StopBits)
        {
            Handshake = Handshake.None,
            DtrEnable = Settings.DtrEnable,
            RtsEnable = Settings.Rts == RtsMode.LowOnTransmit,
            ReadBufferSize = 8192,
            WriteBufferSize = 4096,
            ReadTimeout = 100,
            WriteTimeout = 2000,
        };
        try
        {
            p.Open();
        }
        catch (UnauthorizedAccessException ex)
        {
            p.Dispose();
            throw new ModbusException($"{Settings.PortName} está en uso por otra aplicación (o el conversor quedó tomado). Cierre otros programas o desconecte y vuelva a conectar el USB.", ex);
        }
        catch (IOException ex)
        {
            p.Dispose();
            throw new ModbusException($"No se pudo abrir {Settings.PortName}: {ex.Message}. ¿Se desconectó el conversor?", ex);
        }
        catch (ArgumentException ex)
        {
            p.Dispose();
            throw new ModbusException($"Puerto inválido '{Settings.PortName}': {ex.Message}", ex);
        }
        p.DiscardInBuffer();
        _port = p;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        try { _port?.Close(); } catch { /* ignorar */ }
        _port?.Dispose();
        _port = null;
        return Task.CompletedTask;
    }

    public async Task WriteAsync(byte[] data, CancellationToken ct = default)
    {
        var p = _port ?? throw new ModbusException("Puerto cerrado.");
        try
        {
            if (Settings.Rts != RtsMode.None)
            {
                p.RtsEnable = Settings.Rts == RtsMode.HighOnTransmit;
                p.Write(data, 0, data.Length);
                // Esperar a que el último bit salga físicamente antes de liberar la línea.
                var sw = Stopwatch.StartNew();
                while (p.BytesToWrite > 0 && sw.ElapsedMilliseconds < 2000) await Task.Yield();
                SpinWaitMs(data.Length * CharTimeMs + CharTimeMs);
                p.RtsEnable = Settings.Rts == RtsMode.LowOnTransmit;
            }
            else
            {
                p.Write(data, 0, data.Length);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            throw new ModbusException($"Error escribiendo en {Settings.PortName}: {ex.Message}", ex);
        }
    }

    /// <summary>Espera activa precisa (Task.Delay en Windows tiene resolución de ~15 ms).</summary>
    private static void SpinWaitMs(double ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < ms) Thread.SpinWait(50);
    }

    public Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken ct = default)
    {
        var p = _port ?? throw new ModbusException("Puerto cerrado.");
        return Task.Run(() =>
        {
            try
            {
                if (p.BytesToRead == 0)
                {
                    p.ReadTimeout = Math.Max(1, timeoutMs);
                    int n = p.Read(buffer, offset, count);
                    return n;
                }
                return p.Read(buffer, offset, Math.Min(count, p.BytesToRead));
            }
            catch (TimeoutException) { return 0; }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
            {
                throw new ModbusException($"Error leyendo {Settings.PortName}: {ex.Message}. ¿Se desconectó el conversor?", ex);
            }
        }, ct);
    }

    public byte[] DrainInput()
    {
        var p = _port;
        if (p == null || !p.IsOpen || p.BytesToRead == 0) return Array.Empty<byte>();
        var buf = new byte[p.BytesToRead];
        int n = p.Read(buf, 0, buf.Length);
        return buf.AsSpan(0, n).ToArray();
    }

    public async ValueTask DisposeAsync() => await CloseAsync();
}
