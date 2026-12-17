using System.Diagnostics;
using System.Net.Sockets;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;

namespace MbHero.Core.Transport;

/// <summary>Cliente Modbus TCP con validación MBAP y registro de tráfico.</summary>
public sealed class TcpTransport : IModbusTransport
{
    private readonly TrafficMonitor? _monitor;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;
    private ushort _tid;

    public TcpTransport(string host, int port = 502, TrafficMonitor? monitor = null)
    {
        Host = host; Port = port; _monitor = monitor;
    }

    public string Host { get; }
    public int Port { get; }
    public string Name => $"TCP {Host}:{Port}";
    public int TimeoutMs { get; set; } = 1000;
    public int ConnectTimeoutMs { get; set; } = 3000;
    public bool IsConnected => _client?.Connected == true;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await DisconnectAsync();
        var client = new TcpClient { NoDelay = true };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(ConnectTimeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(Host, Port, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            _monitor?.Error(Name, $"No se pudo conectar en {ConnectTimeoutMs} ms. Verificar IP, cable/red, firewall y que el equipo escuche en el puerto {Port}.");
            throw new ModbusException($"Tiempo de conexión agotado ({ConnectTimeoutMs} ms) a {Host}:{Port}.");
        }
        catch (SocketException ex)
        {
            client.Dispose();
            var hint = ex.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => "Conexión rechazada: el equipo responde pero no hay servidor Modbus en ese puerto (o el puerto está bloqueado).",
                SocketError.HostUnreachable or SocketError.NetworkUnreachable => "Host/red inalcanzable: revisar IP, máscara de subred y gateway.",
                SocketError.HostNotFound => "Nombre de host no encontrado.",
                _ => ex.Message,
            };
            _monitor?.Error(Name, hint);
            throw new ModbusException(hint, ex);
        }
        _client = client;
        _stream = client.GetStream();
        _monitor?.Info(Name, $"Conectado en {sw.Elapsed.TotalMilliseconds:F1} ms (local {client.Client.LocalEndPoint}).");
    }

    public Task DisconnectAsync()
    {
        if (_client != null)
        {
            _stream?.Dispose();
            _client.Dispose();
            _client = null; _stream = null;
            _monitor?.Info(Name, "Desconectado.");
        }
        return Task.CompletedTask;
    }

    public async Task<ModbusPdu?> SendAsync(byte unitId, ModbusPdu request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var stream = _stream ?? throw new ModbusException("No conectado.");
            await DrainStaleAsync(stream);

            var tid = ++_tid;
            var adu = MbapHeader.BuildAdu(tid, unitId, request);
            var sw = Stopwatch.StartNew();
            try
            {
                await stream.WriteAsync(adu, ct);
            }
            catch (IOException ex)
            {
                await LostAsync(ex);
                throw new ModbusException("Conexión perdida al enviar: " + ex.Message, ex);
            }
            _monitor?.Tx(Name, adu, $"TID {tid} UID {unitId} {FunctionCodeInfo.Describe(request.FunctionCode)}");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeoutMs);
            while (true)
            {
                byte[] header = new byte[MbapHeader.Size];
                byte[] body;
                try
                {
                    await ReadExactAsync(stream, header, cts.Token);
                    var h = MbapHeader.Parse(header);
                    if (h.ProtocolId != 0)
                    {
                        _monitor?.Error(Name, $"Protocol ID = {h.ProtocolId} (debe ser 0). ¿El equipo habla Modbus TCP o es RTU sobre TCP?", header);
                        await LostAsync(null);
                        throw new ModbusProtocolException($"Protocol ID inválido ({h.ProtocolId}).");
                    }
                    if (h.Length < 2 || h.Length > 254)
                    {
                        _monitor?.Error(Name, $"Campo Length inválido ({h.Length}).", header);
                        await LostAsync(null);
                        throw new ModbusProtocolException($"Campo Length MBAP inválido ({h.Length}).");
                    }
                    body = new byte[h.Length - 1];
                    await ReadExactAsync(stream, body, cts.Token);
                    var frame = header.Concat(body).ToArray();
                    var ms = sw.Elapsed.TotalMilliseconds;

                    if (h.TransactionId != tid)
                    {
                        _monitor?.Warning(Name, $"Respuesta con TID {h.TransactionId} descartada (se esperaba {tid}). Respuesta tardía de una petición anterior: considerar aumentar el timeout.", frame);
                        continue;
                    }
                    var pdu = new ModbusPdu(body);
                    var summary = pdu.IsException
                        ? $"TID {tid} EXCEPCIÓN {ExceptionCodeInfo.Describe(pdu.ExceptionCode)}"
                        : $"TID {tid} UID {h.UnitId} OK";
                    _monitor?.Rx(Name, frame, summary, ms);
                    if (h.UnitId != unitId)
                        _monitor?.Warning(Name, $"Unit ID de respuesta ({h.UnitId}) distinto al solicitado ({unitId}).");
                    return pdu;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    _monitor?.Error(Name, $"Timeout: sin respuesta en {TimeoutMs} ms (TID {tid}, UID {unitId}). Revisar Unit ID, y si es gateway, el bus serie detrás.");
                    throw new ModbusTimeoutException(TimeoutMs);
                }
                catch (EndOfStreamException)
                {
                    await LostAsync(null);
                    throw new ModbusException("El esclavo cerró la conexión. Algunos equipos cierran el socket ante Unit ID o función no soportada.");
                }
                catch (IOException ex)
                {
                    await LostAsync(ex);
                    throw new ModbusException("Conexión perdida: " + ex.Message, ex);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Descarta y reporta bytes que llegaron fuera de turno (respuestas tardías).</summary>
    private async Task DrainStaleAsync(NetworkStream stream)
    {
        if (!stream.DataAvailable) return;
        var buf = new byte[1024];
        var all = new List<byte>();
        while (stream.DataAvailable && all.Count < 4096)
        {
            int n = await stream.ReadAsync(buf);
            if (n <= 0) break;
            all.AddRange(buf.AsSpan(0, n).ToArray());
        }
        if (all.Count > 0)
            _monitor?.Warning(Name, $"{all.Count} bytes inesperados descartados antes de enviar (respuesta tardía).", all.ToArray());
    }

    private async Task LostAsync(Exception? ex)
    {
        _monitor?.Error(Name, "Conexión cerrada" + (ex != null ? ": " + ex.Message : "."));
        _stream?.Dispose();
        _client?.Dispose();
        _client = null; _stream = null;
        await Task.CompletedTask;
    }

    internal static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) throw new EndOfStreamException();
            read += n;
        }
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
