using System.Threading.Channels;

namespace MbHero.Core.Transport;

/// <summary>Par de canales conectados en memoria (pruebas y demo sin hardware). Puede simular eco local.</summary>
public sealed class MemoryChannel : IByteChannel
{
    private readonly Channel<byte> _rx = Channel.CreateUnbounded<byte>();
    private MemoryChannel? _peer;
    private bool _open;

    public string Name { get; }
    public bool IsOpen => _open;
    public double CharTimeMs { get; set; }
    /// <summary>Simula un conversor half-duplex que devuelve lo transmitido.</summary>
    public bool LocalEcho { get; set; }
    /// <summary>Si se define, se aplica a cada trama escrita (ej. corromper un byte).</summary>
    public Func<byte[], byte[]>? Mangle { get; set; }

    private MemoryChannel(string name) => Name = name;

    public static (MemoryChannel A, MemoryChannel B) CreatePair()
    {
        var a = new MemoryChannel("MEM-A");
        var b = new MemoryChannel("MEM-B");
        a._peer = b; b._peer = a;
        return (a, b);
    }

    public Task OpenAsync(CancellationToken ct = default) { _open = true; return Task.CompletedTask; }
    public Task CloseAsync() { _open = false; return Task.CompletedTask; }

    public Task WriteAsync(byte[] data, CancellationToken ct = default)
    {
        var bytes = Mangle?.Invoke(data) ?? data;
        if (LocalEcho) foreach (var b in data) _rx.Writer.TryWrite(b);
        foreach (var b in bytes) _peer!._rx.Writer.TryWrite(b);
        return Task.CompletedTask;
    }

    public async Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken ct = default)
    {
        int n = 0;
        while (n < count && _rx.Reader.TryRead(out var b)) buffer[offset + n++] = b;
        if (n > 0) return n;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Max(1, timeoutMs));
        try
        {
            if (!await _rx.Reader.WaitToReadAsync(cts.Token)) return 0;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return 0; }
        while (n < count && _rx.Reader.TryRead(out var b)) buffer[offset + n++] = b;
        return n;
    }

    public byte[] DrainInput()
    {
        var l = new List<byte>();
        while (_rx.Reader.TryRead(out var b)) l.Add(b);
        return l.ToArray();
    }

    public ValueTask DisposeAsync() { _open = false; return ValueTask.CompletedTask; }
}
