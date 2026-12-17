using System.IO.Ports;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Transport;

namespace MbHero.Core.Serial;

public sealed record DetectResult(int BaudRate, Parity Parity, StopBits StopBits, byte UnitId, string Detail, bool EchoDetected);
public sealed record DetectProgress(int Done, int Total, string Current);

public static class SerialTools
{
    public static readonly int[] CommonBaudRates = { 9600, 19200, 38400, 57600, 115200, 4800, 2400, 1200 };

    /// <summary>
    /// Prueba combinaciones de baudios/paridad/stop enviando FC03 al esclavo indicado.
    /// Una respuesta válida o una excepción Modbus con CRC correcto confirma la configuración.
    /// </summary>
    public static async Task<List<DetectResult>> DetectAsync(SerialSettings template, byte unitId, ushort address,
        IEnumerable<int> bauds, IEnumerable<Parity> parities, bool tryTwoStopBits, int timeoutMs, bool stopAtFirst,
        IProgress<DetectProgress>? progress, CancellationToken ct, Func<IByteChannel, IByteChannel>? channelFactory = null)
    {
        var combos = (from b in bauds
                      from p in parities
                      from s in (tryTwoStopBits && p == Parity.None ? new[] { StopBits.One, StopBits.Two } : new[] { StopBits.One })
                      select (b, p, s)).ToList();
        var found = new List<DetectResult>();
        int i = 0;
        foreach (var (b, p, s) in combos)
        {
            ct.ThrowIfCancellationRequested();
            var st = template.Clone();
            st.BaudRate = b; st.Parity = p; st.StopBits = s;
            progress?.Report(new DetectProgress(i++, combos.Count, st.Describe()));
            IByteChannel ch = new SerialChannel(st);
            if (channelFactory != null) ch = channelFactory(ch);
            var t = new RtuTransport(ch) { TimeoutMs = timeoutMs, Echo = EchoMode.Auto };
            try
            {
                await t.ConnectAsync(ct);
                var m = new ModbusMaster(t);
                string detail;
                try
                {
                    var r = await m.ReadHoldingRegistersAsync(unitId, address, 1, ct);
                    detail = $"Responde: HR[{address}] = {r[0]}";
                }
                catch (ModbusSlaveException ex)
                {
                    detail = "Responde con excepción " + ExceptionCodeInfo.Describe(ex.Code);
                }
                found.Add(new DetectResult(b, p, s, unitId, detail, t.EchoDetected));
                if (stopAtFirst) break;
            }
            catch (ModbusTimeoutException) { }
            catch (ModbusProtocolException) { }
            finally { await t.DisposeAsync(); }
        }
        progress?.Report(new DetectProgress(combos.Count, combos.Count, ""));
        return found;
    }
}
