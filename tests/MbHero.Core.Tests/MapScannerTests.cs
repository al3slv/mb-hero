using System.Net;
using MbHero.Core.Diagnostics;
using MbHero.Core.Master;
using MbHero.Core.Slave;
using MbHero.Core.Transport;
using Xunit;

namespace MbHero.Core.Tests;

public class MapScannerTests : IAsyncLifetime
{
    private readonly DataStore _store = new();
    private TcpSlaveServer _server = null!;
    private TcpTransport _transport = null!;
    private ModbusMaster _master = null!;

    public async Task InitializeAsync()
    {
        _server = new TcpSlaveServer(new SlaveProcessor(_store)) { BindAddress = IPAddress.Loopback, Port = 0 };
        _server.Start();
        _transport = new TcpTransport("127.0.0.1", _server.LocalPort) { TimeoutMs = 150 };
        await _transport.ConnectAsync();
        _master = new ModbusMaster(_transport);
    }

    public async Task DisposeAsync()
    {
        await _transport.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task FindsGapsExactly()
    {
        _server.Processor.ValidMap.SetRanges(DataArea.HoldingRegisters, "0-49, 100-103, 107, 200-399");
        _store.WriteRegisters(DataArea.HoldingRegisters, 107, new ushort[] { 1234 });
        var scanner = new RegisterMapScanner(_master, 1, new MapScanOptions { Start = 0, End = 499, BlockSize = 100, DelayMs = 0 });
        var ranges = await scanner.ScanAsync(DataArea.HoldingRegisters, null, CancellationToken.None);

        var valid = ranges.Where(r => r.Status == MapStatus.Valid).Select(r => (r.Start, r.End)).ToArray();
        Assert.Equal(new[] { (0, 49), (100, 103), (107, 107), (200, 399) }, valid);
        Assert.All(ranges.Where(r => r.Status != MapStatus.Valid), r => Assert.Equal(MapStatus.IllegalAddress, r.Status));
        Assert.Equal(500, ranges.Sum(r => r.Count));
        Assert.Equal(1234, scanner.Values[DataArea.HoldingRegisters][107]);
    }

    [Fact]
    public async Task SilentDevice_GapsAsNoResponse()
    {
        _server.Processor.ValidMap.SetRanges(DataArea.Coils, "10-19");
        _server.Processor.SilentOnInvalidAddress = true;
        var scanner = new RegisterMapScanner(_master, 1, new MapScanOptions { Start = 0, End = 31, BlockSize = 32, DelayMs = 0 });
        var ranges = await scanner.ScanAsync(DataArea.Coils, null, CancellationToken.None);
        Assert.Equal((10, 19), ranges.Where(r => r.Status == MapStatus.Valid).Select(r => (r.Start, r.End)).Single());
        Assert.Contains(ranges, r => r.Status == MapStatus.NoResponse);
    }

    [Fact]
    public async Task Resolution_LimitsRequests()
    {
        _server.Processor.ValidMap.SetRanges(DataArea.InputRegisters, "0-9");
        var exact = new RegisterMapScanner(_master, 1, new MapScanOptions { End = 999, DelayMs = 0 });
        await exact.ScanAsync(DataArea.InputRegisters, null, CancellationToken.None);
        var coarse = new RegisterMapScanner(_master, 1, new MapScanOptions { End = 999, DelayMs = 0, Resolution = 50 });
        var r = await coarse.ScanAsync(DataArea.InputRegisters, null, CancellationToken.None);
        Assert.True(coarse.Requests < exact.Requests / 5, $"{coarse.Requests} vs {exact.Requests}");
        Assert.Equal(1000, r.Sum(x => x.Count));
    }

    [Fact]
    public async Task AbortsWhenDeviceSilent()
    {
        _server.UnitIds.Add(1);
        var scanner = new RegisterMapScanner(_master, 9, new MapScanOptions { End = 999, DelayMs = 0, MaxConsecutiveTimeouts = 5 });
        await Assert.ThrowsAsync<MbHero.Core.Protocol.ModbusException>(() => scanner.ScanAsync(DataArea.HoldingRegisters, null, CancellationToken.None));
    }
}
