using System.Net.Sockets;

namespace MbHero.Core.Transport;

/// <summary>Socket TCP como canal de bytes (para Modbus RTU encapsulado sobre TCP, típico de conversores serie-Ethernet).</summary>
public sealed class TcpByteChannel : IByteChannel
{
    private TcpClient? _client;
    private NetworkStream? _stream;

    public TcpByteChannel(string host, int port) { Host = host; Port = port; }

    public string Host { get; }
    public int Port { get; }
    public string Name => $"RTU/TCP {Host}:{Port}";
    public bool IsOpen => _client?.Connected == true;
    public double CharTimeMs => 0;
    public int ConnectTimeoutMs { get; set; } = 3000;

    public async Task OpenAsync(CancellationToken ct = default)
    {
        await CloseAsync();
        var c = new TcpClient { NoDelay = true };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(ConnectTimeoutMs);
        try { await c.ConnectAsync(Host, Port, cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            c.Dispose();
            throw new Protocol.ModbusException($"Tiempo de conexión agotado ({ConnectTimeoutMs} ms) a {Host}:{Port}.");
        }
        catch (SocketException ex)
        {
            c.Dispose();
            throw new Protocol.ModbusException(ex.SocketErrorCode == SocketError.ConnectionRefused
                ? $"Conexión rechazada por {Host}:{Port}: revisar el puerto TCP del conversor serie-Ethernet."
                : ex.Message, ex);
        }
        _client = c;
        _stream = c.GetStream();
    }

    public Task CloseAsync()
    {
        _stream?.Dispose();
        _client?.Dispose();
        _client = null; _stream = null;
        return Task.CompletedTask;
    }

    public async Task WriteAsync(byte[] data, CancellationToken ct = default)
    {
        var s = _stream ?? throw new Protocol.ModbusException("No conectado.");
        try { await s.WriteAsync(data, ct); }
        catch (IOException ex) { await CloseAsync(); throw new Protocol.ModbusException("Conexión perdida: " + ex.Message, ex); }
    }

    public async Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken ct = default)
    {
        var s = _stream ?? throw new Protocol.ModbusException("No conectado.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Max(1, timeoutMs));
        try
        {
            int n = await s.ReadAsync(buffer.AsMemory(offset, count), cts.Token);
            if (n == 0) { await CloseAsync(); throw new Protocol.ModbusException("El equipo cerró la conexión."); }
            return n;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return 0;
        }
        catch (IOException ex) { await CloseAsync(); throw new Protocol.ModbusException("Conexión perdida: " + ex.Message, ex); }
    }

    public byte[] DrainInput()
    {
        if (_stream == null || !_stream.DataAvailable) return Array.Empty<byte>();
        var l = new List<byte>();
        var buf = new byte[512];
        while (_stream.DataAvailable && l.Count < 8192)
        {
            int n = _stream.Read(buf, 0, buf.Length);
            if (n <= 0) break;
            l.AddRange(buf.AsSpan(0, n).ToArray());
        }
        return l.ToArray();
    }

    public async ValueTask DisposeAsync() => await CloseAsync();
}
