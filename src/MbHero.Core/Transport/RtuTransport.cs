using System.Diagnostics;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;

namespace MbHero.Core.Transport;

/// <summary>
/// Maestro Modbus RTU sobre cualquier canal de bytes (puerto COM o TCP).
/// Gestiona silencio 3.5T, eco local, longitud de trama, CRC y resincronización.
/// </summary>
public sealed class RtuTransport : IModbusTransport
{
    private readonly IByteChannel _channel;
    private readonly TrafficMonitor? _monitor;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Stopwatch _sinceLastActivity = Stopwatch.StartNew();
    private bool _echoConfirmed;

    public RtuTransport(IByteChannel channel, TrafficMonitor? monitor = null)
    {
        _channel = channel; _monitor = monitor;
    }

    public string Name => _channel.Name;
    public bool IsConnected => _channel.IsOpen;
    public int TimeoutMs { get; set; } = 1000;
    public EchoMode Echo { get; set; } = EchoMode.Auto;
    /// <summary>Silencio previo a transmitir (ms). 0 = automático (3.5 caracteres).</summary>
    public double InterFrameMs { get; set; }
    /// <summary>Silencio que marca fin de trama cuando la longitud no se conoce. 0 = automático.</summary>
    public int EndOfFrameSilenceMs { get; set; }
    /// <summary>Espera tras un broadcast (dirección 0) antes de la próxima petición.</summary>
    public int BroadcastDelayMs { get; set; } = 100;
    public bool EchoDetected => _echoConfirmed;

    // > 19200 baudios la norma fija 1.75 ms (10 bits a 19200 = 0.52 ms por carácter).
    private double AutoInterFrame => _channel.CharTimeMs <= 0 ? 0 : (_channel.CharTimeMs < 0.52 ? 1.75 : 3.5 * _channel.CharTimeMs);
    // Los conversores USB entregan datos en paquetes (latencia de 1 a 16 ms): el silencio de fin de trama no puede ser 3.5T puro.
    private int Silence => EndOfFrameSilenceMs > 0 ? EndOfFrameSilenceMs : (int)Math.Max(20, Math.Ceiling(_channel.CharTimeMs * 5));

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await _channel.OpenAsync(ct);
        _echoConfirmed = false;
        _monitor?.Info(Name, $"Abierto. Timeout {TimeoutMs} ms, silencio inter-trama {(InterFrameMs > 0 ? InterFrameMs : AutoInterFrame):F2} ms, eco: {Echo}.");
    }

    public async Task DisconnectAsync()
    {
        if (_channel.IsOpen) { await _channel.CloseAsync(); _monitor?.Info(Name, "Cerrado."); }
    }

    public async Task<ModbusPdu?> SendAsync(byte unitId, ModbusPdu request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_channel.IsOpen) throw new ModbusException("Puerto/conexión cerrado.");
            var stale = _channel.DrainInput();
            if (stale.Length > 0)
                _monitor?.Warning(Name, $"{stale.Length} bytes inesperados antes de transmitir (respuesta tardía, otro maestro en el bus o ruido).", stale);

            var frame = RtuFrame.Build(unitId, request);
            var gap = InterFrameMs > 0 ? InterFrameMs : AutoInterFrame;
            var wait = gap - _sinceLastActivity.Elapsed.TotalMilliseconds;
            if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait)), ct);

            var sw = Stopwatch.StartNew();
            await _channel.WriteAsync(frame, ct);
            _sinceLastActivity.Restart();
            _monitor?.Tx(Name, frame, $"Esclavo {unitId} {FunctionCodeInfo.Describe(request.FunctionCode)}");

            if (unitId == 0)
            {
                await Task.Delay(BroadcastDelayMs, ct);
                if (Echo != EchoMode.Off) _channel.DrainInput();
                return null;
            }

            var resp = await ReadResponseAsync(frame, unitId, sw, ct);
            _sinceLastActivity.Restart();
            return resp;
        }
        finally { _gate.Release(); }
    }

    private async Task<ModbusPdu> ReadResponseAsync(byte[] sent, byte unitId, Stopwatch sw, CancellationToken ct)
    {
        var buf = new List<byte>(256);
        var chunk = new byte[512];
        bool echoChecked = Echo == EchoMode.Off;
        byte[]? strippedEcho = null;
        bool echoKnownBefore = _echoConfirmed;
        bool needDrain = false;

        while (true)
        {
            // ¿Ya tenemos el eco completo?
            if (!echoChecked && buf.Count > 0)
            {
                bool prefix = IsPrefixOf(buf, sent);
                if (prefix && buf.Count >= sent.Length)
                {
                    buf.RemoveRange(0, sent.Length);
                    strippedEcho = sent;
                    echoChecked = true;
                    if (!_echoConfirmed)
                    {
                        _echoConfirmed = true;
                        _monitor?.Warning(Name, "Eco local detectado (conversor half-duplex devuelve lo transmitido). Se descarta automáticamente.", sent);
                    }
                    sw.Restart();
                }
                else if (!prefix)
                {
                    echoChecked = true;
                    if (Echo == EchoMode.On)
                        _monitor?.Warning(Name, "Se esperaba eco local y no llegó: ¿el conversor no hace eco? Pruebe Eco = Auto/Off.");
                }
            }

            int expected = echoChecked ? RtuFraming.ResponseLength(buf) : -1;
            if (expected > 0 && buf.Count >= expected)
            {
                if (Crc16.Check(buf.Take(expected).ToArray())) return Finish(buf, expected, unitId, sw);
                // CRC inválido con la longitud esperada: puede haber basura delante. Seguir leyendo hasta el silencio
                // para intentar rescatar la trama completa.
                needDrain = true;
            }

            int timeout = buf.Count == 0 ? Math.Max(1, TimeoutMs - (int)sw.ElapsedMilliseconds) : Silence;
            int n = buf.Count == 0 && timeout <= 1 ? 0 : await _channel.ReadAsync(chunk, 0, chunk.Length, timeout, ct);
            if (n > 0) { buf.AddRange(chunk.AsSpan(0, n).ToArray()); continue; }

            // Sin más datos
            if (buf.Count == 0)
            {
                if (strippedEcho != null && Echo == EchoMode.Auto && !echoKnownBefore && RtuFraming.ResponseLength(strippedEcho) == strippedEcho.Length)
                {
                    // La "respuesta" era idéntica a la petición (FC05/06/08): no era eco.
                    _echoConfirmed = false;
                    return Finish(new List<byte>(strippedEcho), strippedEcho.Length, unitId, sw);
                }
                var hint = strippedEcho != null
                    ? "Solo se recibió el eco: el esclavo no respondió. Revisar dirección, baudios/paridad, cableado A/B."
                    : "Revisar: dirección de esclavo, baudios/paridad, cableado A/B invertido, terminación, alimentación del conversor.";
                _monitor?.Error(Name, $"Timeout: sin respuesta en {TimeoutMs} ms del esclavo {unitId}. {hint}");
                throw new ModbusTimeoutException(TimeoutMs);
            }
            if (!echoChecked) { echoChecked = true; continue; }
            if (needDrain || expected == 0) return Finish(buf, buf.Count, unitId, sw);

            // Trama incompleta: intentar rescatar una trama válida dentro de lo recibido
            return Finish(buf, buf.Count, unitId, sw);
        }
    }

    private ModbusPdu Finish(List<byte> buf, int length, byte unitId, Stopwatch sw)
    {
        var frame = buf.Take(length).ToArray();
        var ms = sw.Elapsed.TotalMilliseconds;
        var extra = buf.Skip(length).ToArray();

        if (!Crc16.Check(frame))
        {
            // Resincronizar: buscar una respuesta válida para este esclavo dentro de los bytes recibidos
            var all = buf.ToArray();
            foreach (var (f, ok) in RtuFraming.Split(all))
            {
                if (ok && f[0] == unitId && f.Length >= 4)
                {
                    _monitor?.Warning(Name, "Bytes basura alrededor de la respuesta (ruido, baudios cercanos o eco parcial). Se rescató una trama válida.", all);
                    return Accept(f, unitId, ms);
                }
            }
            var expected = RtuFraming.ResponseLength(buf);
            string why = expected > 0 && all.Length < expected
                ? $"Trama incompleta: llegaron {all.Length} de {expected} bytes. Revisar baudios, interferencias o el timeout de fin de trama."
                : "CRC inválido: revisar baudios/paridad/bits de parada, ruido, terminación de 120 Ω y referencia GND.";
            _monitor?.Error(Name, why, all);
            throw new ModbusProtocolException(why);
        }
        if (extra.Length > 0)
            _monitor?.Warning(Name, $"{extra.Length} bytes extra después de la respuesta.", extra);
        return Accept(frame, unitId, ms);
    }

    private ModbusPdu Accept(byte[] frame, byte unitId, double ms)
    {
        var pdu = new ModbusPdu(frame[1..^2]);
        var summary = pdu.IsException
            ? $"Esclavo {frame[0]} EXCEPCIÓN {ExceptionCodeInfo.Describe(pdu.ExceptionCode)}"
            : $"Esclavo {frame[0]} OK, CRC correcto";
        _monitor?.Rx(Name, frame, summary, ms);
        if (frame[0] != unitId)
        {
            _monitor?.Error(Name, $"Respondió la dirección {frame[0]} en lugar de {unitId}: posible conflicto de direcciones en el bus.");
            throw new ModbusProtocolException($"Respuesta de la dirección {frame[0]}, se esperaba {unitId}.");
        }
        return pdu;
    }

    private static bool IsPrefixOf(List<byte> buf, byte[] sent)
    {
        int n = Math.Min(buf.Count, sent.Length);
        for (int i = 0; i < n; i++) if (buf[i] != sent[i]) return false;
        return true;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
