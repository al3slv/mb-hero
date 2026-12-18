using System.Diagnostics;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using MbHero.Core.Transport;

namespace MbHero.Core.Slave;

/// <summary>Esclavo Modbus RTU sobre un canal de bytes (puerto COM o TCP).</summary>
public sealed class RtuSlaveServer : IAsyncDisposable
{
    private readonly IByteChannel _channel;
    private readonly TrafficMonitor? _monitor;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public RtuSlaveServer(IByteChannel channel, SlaveProcessor processor, TrafficMonitor? monitor = null)
    {
        _channel = channel; Processor = processor; _monitor = monitor;
    }

    public SlaveProcessor Processor { get; }
    public CommStatistics Statistics { get; } = new();
    public HashSet<byte> UnitIds { get; } = new();
    /// <summary>Varios esclavos en el mismo bus (uno por dirección). Si se define, reemplaza a UnitIds/Processor.</summary>
    public SlaveRouter? Router { get; set; }
    /// <summary>Descartar el eco de nuestras propias respuestas (conversores half-duplex).</summary>
    public bool DiscardEcho { get; set; }
    public int EndOfFrameSilenceMs { get; set; }
    public bool IsRunning => _loop != null;
    private string Name => "Esclavo " + _channel.Name;
    private int Silence => EndOfFrameSilenceMs > 0 ? EndOfFrameSilenceMs : (int)Math.Max(20, Math.Ceiling(_channel.CharTimeMs * 5));

    public async Task StartAsync()
    {
        if (_loop != null) return;
        await _channel.OpenAsync();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        var ids = Router != null ? Router.Describe() : UnitIds.Count == 0 ? "todas" : string.Join(",", UnitIds.OrderBy(x => x));
        _monitor?.Info(Name, $"Escuchando. Direcciones: {ids}.");
    }

    public async Task StopAsync()
    {
        if (_loop == null) return;
        _cts!.Cancel();
        try { await _loop; } catch { /* cierre */ }
        _loop = null;
        await _channel.CloseAsync();
        _monitor?.Info(Name, "Detenido.");
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var buf = new List<byte>(512);
        var chunk = new byte[512];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                int n = await _channel.ReadAsync(chunk, 0, chunk.Length, buf.Count == 0 ? 500 : Silence, ct);
                if (n > 0)
                {
                    buf.AddRange(chunk.AsSpan(0, n).ToArray());
                    int len = RtuFraming.RequestLength(buf);
                    if (len > 0 && buf.Count >= len && Crc16.Check(buf.Take(len).ToArray().AsSpan()))
                    {
                        var frame = buf.Take(len).ToArray();
                        buf.RemoveRange(0, len);
                        await HandleAsync(frame, ct);
                    }
                    continue;
                }
                if (buf.Count == 0) continue;

                // Silencio: procesar lo acumulado (puede contener varias tramas o tramas de otros equipos)
                var data = buf.ToArray();
                buf.Clear();
                foreach (var (f, ok) in RtuFraming.Split(data))
                {
                    if (!ok)
                    {
                        Statistics.RecordProtocolError();
                        _monitor?.Error(Name, "Trama con CRC inválido o incompleta: revisar baudios/paridad, ruido o terminación.", f);
                        continue;
                    }
                    await HandleAsync(f, ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _monitor?.Error(Name, ex.Message);
                await Task.Delay(500, CancellationToken.None);
                if (!_channel.IsOpen)
                {
                    try { await _channel.OpenAsync(ct); } catch { /* reintentar */ }
                }
            }
        }
    }

    private async Task HandleAsync(byte[] frame, CancellationToken ct)
    {
        byte addr = frame[0];
        var req = new ModbusPdu(frame[1..^2]);
        var processor = addr == 0 ? null
            : Router != null ? Router.Resolve(addr)
            : UnitIds.Count == 0 || UnitIds.Contains(addr) ? Processor : null;
        if (addr != 0 && processor == null)
        {
            _monitor?.Info(Name, $"Trama para la dirección {addr} (no es este esclavo): {Hex.ToHex(frame)}");
            return;
        }
        _monitor?.Rx(Name, frame, $"Dir {addr}{(addr == 0 ? " (broadcast)" : "")} {FunctionCodeInfo.Describe(req.FunctionCode)}");

        var sw = Stopwatch.StartNew();
        if (addr == 0)
        {
            // Broadcast: lo aplican todos los esclavos simulados y nadie responde.
            foreach (var p in Router?.All ?? new[] { Processor }) p.Process(req);
            Statistics.RecordSuccess(sw.Elapsed.TotalMilliseconds);
            return;
        }
        if (processor!.ResponseDelayMs > 0) await Task.Delay(processor.ResponseDelayMs, ct);
        var resp = processor.Process(req);
        if (resp == null)
        {
            _monitor?.Warning(Name, "Dirección inválida: sin respuesta (modo 'no responder' activo).");
            Statistics.RecordTimeout();
            return;
        }
        // Silencio mínimo antes de responder
        var gap = _channel.CharTimeMs * 3.5;
        if (gap > 0) await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(2, gap)), ct);
        var outFrame = RtuFrame.Build(addr, resp);
        await _channel.WriteAsync(outFrame, ct);
        if (DiscardEcho)
        {
            var junk = new byte[outFrame.Length];
            int got = 0;
            while (got < outFrame.Length)
            {
                int n = await _channel.ReadAsync(junk, got, outFrame.Length - got, Silence * 2, ct);
                if (n == 0) break;
                got += n;
            }
        }
        var ms = sw.Elapsed.TotalMilliseconds;
        if (resp.IsException)
        {
            Statistics.RecordException(ms);
            _monitor?.Tx(Name, outFrame, $"EXCEPCIÓN {ExceptionCodeInfo.Describe(resp.ExceptionCode)}");
        }
        else
        {
            Statistics.RecordSuccess(ms);
            _monitor?.Tx(Name, outFrame, "Respuesta OK");
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
