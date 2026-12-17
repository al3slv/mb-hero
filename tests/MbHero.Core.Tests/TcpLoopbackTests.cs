using System.Net;
using MbHero.Core.Diagnostics;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Slave;
using MbHero.Core.Transport;
using Xunit;

namespace MbHero.Core.Tests;

/// <summary>Maestro y esclavo reales comunicándose por localhost.</summary>
public class TcpLoopbackTests : IAsyncLifetime
{
    private readonly DataStore _store = new();
    private readonly TrafficMonitor _monitor = new();
    private readonly List<TrafficEntry> _log = new();
    private TcpSlaveServer _server = null!;
    private TcpTransport _transport = null!;
    private ModbusMaster _master = null!;

    public async Task InitializeAsync()
    {
        _monitor.EntryAdded += e => { lock (_log) _log.Add(e); };
        _server = new TcpSlaveServer(new SlaveProcessor(_store), _monitor) { BindAddress = IPAddress.Loopback, Port = 0 };
        _server.UnitIds.Add(1);
        _server.Start();
        _transport = new TcpTransport("127.0.0.1", _server.LocalPort, _monitor) { TimeoutMs = 500 };
        await _transport.ConnectAsync();
        _master = new ModbusMaster(_transport);
    }

    public async Task DisposeAsync()
    {
        await _transport.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task WriteAndReadRegisters()
    {
        await _master.WriteMultipleRegistersAsync(1, 0, new ushort[] { 10, 20, 30 });
        await _master.WriteSingleRegisterAsync(1, 3, 40);
        var r = await _master.ReadHoldingRegistersAsync(1, 0, 4);
        Assert.Equal(new ushort[] { 10, 20, 30, 40 }, r);
        Assert.Equal(3, _master.Statistics.Snapshot().Ok);
    }

    [Fact]
    public async Task WriteAndReadCoils()
    {
        await _master.WriteMultipleCoilsAsync(1, 5, new[] { true, false, true });
        await _master.WriteSingleCoilAsync(1, 8, true);
        var r = await _master.ReadCoilsAsync(1, 5, 4);
        Assert.Equal(new[] { true, false, true, true }, r);
    }

    [Fact]
    public async Task InputAreas_ReadFromStore()
    {
        _store.WriteRegisters(DataArea.InputRegisters, 0, new ushort[] { 7 });
        _store.WriteBits(DataArea.DiscreteInputs, 0, new[] { true });
        Assert.Equal(7, (await _master.ReadInputRegistersAsync(1, 0, 1))[0]);
        Assert.True((await _master.ReadDiscreteInputsAsync(1, 0, 1))[0]);
    }

    [Fact]
    public async Task WrongUnitId_Timeout()
    {
        await Assert.ThrowsAsync<ModbusTimeoutException>(() => _master.ReadHoldingRegistersAsync(9, 0, 1));
        Assert.Equal(1, _master.Statistics.Snapshot().Timeouts);
        Assert.Contains(_log, e => e.Direction == TrafficDirection.Error && e.Summary.Contains("Timeout"));
    }

    [Fact]
    public async Task SlowSlave_LateResponseIsDiscarded()
    {
        _server.Processor.ResponseDelayMs = 700;
        await Assert.ThrowsAsync<ModbusTimeoutException>(() => _master.ReadHoldingRegistersAsync(1, 0, 1));
        _server.Processor.ResponseDelayMs = 0;
        await Task.Delay(400);
        _store.WriteRegisters(DataArea.HoldingRegisters, 0, new ushort[] { 55 });
        var r = await _master.ReadHoldingRegistersAsync(1, 0, 1);
        Assert.Equal(55, r[0]);
        Assert.Contains(_log, e => e.Direction == TrafficDirection.Warning);
    }

    [Fact]
    public async Task SlaveException_IsReported()
    {
        _server.Processor.AddressLimit = 10;
        var ex = await Assert.ThrowsAsync<ModbusSlaveException>(() => _master.ReadHoldingRegistersAsync(1, 8, 5));
        Assert.Equal((byte)ExceptionCode.IllegalDataAddress, ex.Code);
        Assert.Equal(1, _master.Statistics.Snapshot().Exceptions);
    }

    [Fact]
    public async Task UnitIdScan_FindsSlave()
    {
        _transport.TimeoutMs = 150;
        var results = new List<ScanResult>();
        await NetworkTools.ScanUnitIdsAsync(_transport, 0, 3, 0, new SyncProgress<ScanResult>(results.Add), CancellationToken.None);
        Assert.Equal(ScanOutcome.Responded, results.Single(r => r.UnitId == 1).Outcome);
        Assert.All(results.Where(r => r.UnitId != 1), r => Assert.Equal(ScanOutcome.Timeout, r.Outcome));
    }

    [Fact]
    public async Task ConnectRefused_FriendlyMessage()
    {
        var t = new TcpTransport("127.0.0.1", 1);
        var ex = await Assert.ThrowsAsync<ModbusException>(() => t.ConnectAsync());
        Assert.Contains("rechazada", ex.Message);
    }

    private sealed class SyncProgress<T>(Action<T> a) : IProgress<T> { public void Report(T v) => a(v); }
}
