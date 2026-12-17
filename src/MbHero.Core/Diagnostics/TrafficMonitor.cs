using MbHero.Core.Protocol;

namespace MbHero.Core.Diagnostics;

public enum TrafficDirection { Tx, Rx, Info, Warning, Error }

/// <summary>Una entrada del monitor de tráfico: trama cruda + interpretación.</summary>
public sealed record TrafficEntry(
    DateTime Timestamp,
    string Channel,
    TrafficDirection Direction,
    byte[] Data,
    string Summary,
    double? ElapsedMs = null)
{
    public string Hex => Protocol.Hex.ToHex(Data);
}

/// <summary>Punto central donde todos los transportes publican lo que envían/reciben.</summary>
public sealed class TrafficMonitor
{
    public event Action<TrafficEntry>? EntryAdded;

    public void Add(TrafficEntry e) => EntryAdded?.Invoke(e);

    public void Tx(string channel, byte[] data, string summary) =>
        Add(new TrafficEntry(DateTime.Now, channel, TrafficDirection.Tx, data, summary));

    public void Rx(string channel, byte[] data, string summary, double? elapsedMs = null) =>
        Add(new TrafficEntry(DateTime.Now, channel, TrafficDirection.Rx, data, summary, elapsedMs));

    public void Info(string channel, string text) =>
        Add(new TrafficEntry(DateTime.Now, channel, TrafficDirection.Info, Array.Empty<byte>(), text));

    public void Warning(string channel, string text, byte[]? data = null) =>
        Add(new TrafficEntry(DateTime.Now, channel, TrafficDirection.Warning, data ?? Array.Empty<byte>(), text));

    public void Error(string channel, string text, byte[]? data = null) =>
        Add(new TrafficEntry(DateTime.Now, channel, TrafficDirection.Error, data ?? Array.Empty<byte>(), text));
}
