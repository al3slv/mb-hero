using System.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Transport;

namespace MbHero.Core.Diagnostics;

public sealed record SniffedFrame(DateTime Timestamp, double GapMs, byte[] Data, bool CrcOk, string Summary, FrameRole Role);

/// <summary>
/// Monitor pasivo de bus RS-485: escucha sin transmitir y separa las tramas
/// de otros maestros/esclavos por silencio y CRC.
/// </summary>
public sealed class RtuSniffer : IAsyncDisposable
{
    private readonly IByteChannel _channel;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private byte[]? _lastRequest;

    public RtuSniffer(IByteChannel channel) => _channel = channel;

    public event Action<SniffedFrame>? FrameCaptured;
    public int EndOfFrameSilenceMs { get; set; }
    public long FramesOk { get; private set; }
    public long FramesBad { get; private set; }
    public bool IsRunning => _loop != null;
    private int Silence => EndOfFrameSilenceMs > 0 ? EndOfFrameSilenceMs : (int)Math.Max(10, Math.Ceiling(_channel.CharTimeMs * 3.5));

    public async Task StartAsync()
    {
        if (_loop != null) return;
        await _channel.OpenAsync();
        FramesOk = FramesBad = 0;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        if (_loop == null) return;
        _cts!.Cancel();
        try { await _loop; } catch { /* cierre */ }
        _loop = null;
        await _channel.CloseAsync();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var buf = new List<byte>(1024);
        var chunk = new byte[1024];
        var sinceLast = Stopwatch.StartNew();
        double gapBefore = 0;
        while (!ct.IsCancellationRequested)
        {
            int n;
            try { n = await _channel.ReadAsync(chunk, 0, chunk.Length, buf.Count == 0 ? 500 : Silence, ct); }
            catch (OperationCanceledException) { break; }
            if (n > 0)
            {
                if (buf.Count == 0) gapBefore = sinceLast.Elapsed.TotalMilliseconds;
                buf.AddRange(chunk.AsSpan(0, n).ToArray());
                sinceLast.Restart();
                if (buf.Count < 4096) continue;
            }
            if (buf.Count == 0) continue;
            var data = buf.ToArray();
            buf.Clear();
            bool first = true;
            foreach (var (f, ok) in RtuFraming.Split(data))
            {
                Emit(f, ok, first ? gapBefore : 0);
                first = false;
            }
        }
    }

    private void Emit(byte[] f, bool ok, double gap)
    {
        if (ok) FramesOk++; else FramesBad++;
        FrameRole role = FrameRole.Auto;
        string summary;
        if (ok)
        {
            // Una trama igual en dirección/función a la última petición, y con longitud de respuesta, es respuesta.
            if (_lastRequest != null && f[0] == _lastRequest[0] && (f[1] & 0x7F) == _lastRequest[1] && !f.SequenceEqual(_lastRequest))
                role = FrameRole.Response;
            var a = FrameAnalyzer.Analyze(f, FrameType.Rtu, role);
            role = a.DetectedRole;
            if (role == FrameRole.Request) _lastRequest = f; else _lastRequest = null;
            var fc = f[1];
            summary = $"Dir {f[0]} {(role == FrameRole.Request ? "PETICIÓN" : "RESPUESTA")} {FunctionCodeInfo.Describe(fc)}"
                      + ((fc & 0x80) != 0 && f.Length > 2 ? $" - {ExceptionCodeInfo.Describe(f[2])}" : "")
                      + (a.Errors.Count > 0 ? " | " + string.Join("; ", a.Errors) : "");
        }
        else
        {
            summary = f.Length < 4 ? "Fragmento/ruido" : "CRC inválido o trama corrupta: baudios/paridad incorrectos, colisión de dos maestros o ruido.";
        }
        FrameCaptured?.Invoke(new SniffedFrame(DateTime.Now, gap, f, ok, summary, role));
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
