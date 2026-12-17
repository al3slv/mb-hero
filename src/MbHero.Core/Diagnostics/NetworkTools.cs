using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Transport;

namespace MbHero.Core.Diagnostics;

public sealed record ProbeResult(bool Ok, string Message, double? Ms = null);

public enum ScanOutcome { Responded, Exception, Timeout, Error }
public sealed record ScanResult(byte UnitId, ScanOutcome Outcome, string Detail, double? Ms);

/// <summary>Herramientas de diagnóstico de red para Modbus TCP.</summary>
public static class NetworkTools
{
    public static async Task<ProbeResult> PingAsync(string host, int timeoutMs = 1000)
    {
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync(host, timeoutMs);
            return r.Status == IPStatus.Success
                ? new(true, $"Ping OK: {r.Address} en {r.RoundtripTime} ms (TTL {r.Options?.Ttl})", r.RoundtripTime)
                : new(false, $"Ping sin respuesta ({r.Status}). Puede ser normal si el equipo bloquea ICMP.");
        }
        catch (Exception ex)
        {
            return new(false, "Ping falló: " + (ex.InnerException?.Message ?? ex.Message));
        }
    }

    public static async Task<ProbeResult> TcpPortAsync(string host, int port, int timeoutMs = 2000)
    {
        using var c = new TcpClient();
        using var cts = new CancellationTokenSource(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            await c.ConnectAsync(host, port, cts.Token);
            return new(true, $"Puerto {port} abierto: conexión TCP en {sw.Elapsed.TotalMilliseconds:F1} ms", sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return new(false, $"Puerto {port}: sin respuesta en {timeoutMs} ms (filtrado por firewall o host apagado).");
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return new(false, $"Puerto {port} cerrado: el host responde pero rechaza la conexión.");
        }
        catch (Exception ex)
        {
            return new(false, $"Puerto {port}: {ex.Message}");
        }
    }

    /// <summary>
    /// Recorre Unit IDs enviando FC03 (1 registro en la dirección indicada).
    /// Una excepción Modbus también indica que el Unit ID existe.
    /// </summary>
    public static async Task ScanUnitIdsAsync(IModbusTransport transport, byte from, byte to, ushort address,
        IProgress<ScanResult> progress, CancellationToken ct)
    {
        var master = new ModbusMaster(transport);
        for (int id = from; id <= to; id++)
        {
            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            try
            {
                if (!transport.IsConnected) await transport.ConnectAsync(ct);
                var regs = await master.ReadHoldingRegistersAsync((byte)id, address, 1, ct);
                progress.Report(new((byte)id, ScanOutcome.Responded, $"Responde. HR[{address}] = {regs[0]}", sw.Elapsed.TotalMilliseconds));
            }
            catch (ModbusSlaveException ex)
            {
                progress.Report(new((byte)id, ScanOutcome.Exception, "Responde con excepción: " + ExceptionCodeInfo.Describe(ex.Code), sw.Elapsed.TotalMilliseconds));
            }
            catch (ModbusTimeoutException)
            {
                progress.Report(new((byte)id, ScanOutcome.Timeout, "Sin respuesta", null));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                progress.Report(new((byte)id, ScanOutcome.Error, ex.Message, null));
            }
        }
    }
}
