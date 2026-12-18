using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;

namespace MbHero.Core.Slave;

/// <summary>Servidor (esclavo) Modbus TCP. Atiende múltiples maestros simultáneos.</summary>
public sealed class TcpSlaveServer : IAsyncDisposable
{
    private readonly TrafficMonitor? _monitor;
    private readonly ConcurrentDictionary<TcpClient, string> _clients = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public TcpSlaveServer(SlaveProcessor processor, TrafficMonitor? monitor = null)
    {
        Processor = processor; _monitor = monitor;
    }

    public SlaveProcessor Processor { get; }
    public CommStatistics Statistics { get; } = new();
    public IPAddress BindAddress { get; set; } = IPAddress.Any;
    public int Port { get; set; } = 502;

    /// <summary>Unit IDs a los que responde. Vacío = responde a todos.</summary>
    public HashSet<byte> UnitIds { get; } = new();

    /// <summary>Varios esclavos en el mismo puerto (uno por Unit ID). Si se define, reemplaza a UnitIds/Processor.</summary>
    public SlaveRouter? Router { get; set; }

    private SlaveProcessor? Resolve(byte unitId) =>
        Router != null ? Router.Resolve(unitId) : (UnitIds.Count == 0 || UnitIds.Contains(unitId) ? Processor : null);

    public bool IsRunning => _listener != null;
    public IReadOnlyCollection<string> Clients => _clients.Values.ToArray();
    public event Action? ClientsChanged;
    private string Name => $"Esclavo TCP :{LocalPort}";

    public int LocalPort => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? Port;

    public void Start()
    {
        if (_listener != null) return;
        var listener = new TcpListener(BindAddress, Port);
        try
        {
            listener.Start();
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            throw new ModbusException($"El puerto {Port} ya está en uso por otra aplicación.", ex);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
        {
            throw new ModbusException($"Acceso denegado al puerto {Port}. Probar otro puerto (ej. 5020) o revisar permisos/firewall.", ex);
        }
        _listener = listener;
        _cts = new CancellationTokenSource();
        _acceptLoop = AcceptLoopAsync(_cts.Token);
        _monitor?.Info($"Esclavo TCP :{LocalPort}", $"Escuchando en {BindAddress}:{LocalPort}.");
    }

    public async Task StopAsync()
    {
        if (_listener == null) return;
        _cts!.Cancel();
        _listener.Stop();
        foreach (var c in _clients.Keys) c.Dispose();
        _clients.Clear();
        ClientsChanged?.Invoke();
        try { if (_acceptLoop != null) await _acceptLoop; } catch { /* cierre */ }
        _listener = null;
        _monitor?.Info(Name, "Detenido.");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(ct); }
            catch { break; }
            client.NoDelay = true;
            var ep = client.Client.RemoteEndPoint?.ToString() ?? "?";
            _clients[client] = ep;
            ClientsChanged?.Invoke();
            _monitor?.Info(Name, $"Maestro conectado desde {ep}.");
            _ = HandleClientAsync(client, ep, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, string ep, CancellationToken ct)
    {
        var channel = $"{Name} ← {ep}";
        try
        {
            using var stream = client.GetStream();
            var header = new byte[MbapHeader.Size];
            while (!ct.IsCancellationRequested)
            {
                await ReadExactAsync(stream, header, ct);
                var h = MbapHeader.Parse(header);
                if (h.ProtocolId != 0 || h.Length < 2 || h.Length > 254)
                {
                    _monitor?.Error(channel, $"Cabecera MBAP inválida (Protocol ID {h.ProtocolId}, Length {h.Length}). Se cierra la conexión.", header);
                    Statistics.RecordProtocolError();
                    break;
                }
                var body = new byte[h.Length - 1];
                await ReadExactAsync(stream, body, ct);
                var frame = header.Concat(body).ToArray();
                var req = new ModbusPdu(body);
                _monitor?.Rx(channel, frame, $"TID {h.TransactionId} UID {h.UnitId} {FunctionCodeInfo.Describe(req.FunctionCode)}");

                var processor = Resolve(h.UnitId);
                if (processor == null)
                {
                    _monitor?.Warning(channel, $"Unit ID {h.UnitId} no configurado en este esclavo: petición ignorada (el maestro verá timeout).");
                    Statistics.RecordTimeout();
                    continue;
                }

                var started = DateTime.Now;
                if (processor.ResponseDelayMs > 0) await Task.Delay(processor.ResponseDelayMs, ct);
                var resp = processor.Process(req);
                if (resp == null)
                {
                    _monitor?.Warning(channel, "Dirección inválida: sin respuesta (modo 'no responder' activo).");
                    Statistics.RecordTimeout();
                    continue;
                }
                var adu = MbapHeader.BuildAdu(h.TransactionId, h.UnitId, resp);
                await stream.WriteAsync(adu, ct);
                var ms = (DateTime.Now - started).TotalMilliseconds;
                if (resp.IsException)
                {
                    Statistics.RecordException(ms);
                    _monitor?.Tx(channel, adu, $"TID {h.TransactionId} EXCEPCIÓN {ExceptionCodeInfo.Describe(resp.ExceptionCode)}");
                }
                else
                {
                    Statistics.RecordSuccess(ms);
                    _monitor?.Tx(channel, adu, $"TID {h.TransactionId} respuesta OK");
                }
            }
        }
        catch (EndOfStreamException) { }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            _monitor?.Error(channel, "Error: " + ex.Message);
        }
        finally
        {
            client.Dispose();
            if (_clients.TryRemove(client, out _))
            {
                ClientsChanged?.Invoke();
                _monitor?.Info(Name, $"Maestro {ep} desconectado.");
            }
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) throw new EndOfStreamException();
            read += n;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
