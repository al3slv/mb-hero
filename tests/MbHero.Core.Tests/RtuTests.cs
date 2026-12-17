using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using MbHero.Core.Diagnostics;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Serial;
using MbHero.Core.Slave;
using MbHero.Core.Transport;
using Xunit;

namespace MbHero.Core.Tests;

public class RtuTests : IAsyncLifetime
{
    private readonly DataStore _store = new();
    private readonly TrafficMonitor _monitor = new();
    private readonly List<TrafficEntry> _log = new();
    private MemoryChannel _masterCh = null!, _slaveCh = null!;
    private RtuSlaveServer _slave = null!;
    private RtuTransport _transport = null!;
    private ModbusMaster _master = null!;

    public async Task InitializeAsync()
    {
        _monitor.EntryAdded += e => { lock (_log) _log.Add(e); };
        (_masterCh, _slaveCh) = MemoryChannel.CreatePair();
        _slave = new RtuSlaveServer(_slaveCh, new SlaveProcessor(_store), _monitor);
        _slave.UnitIds.Add(5);
        await _slave.StartAsync();
        _transport = new RtuTransport(_masterCh, _monitor) { TimeoutMs = 300 };
        await _transport.ConnectAsync();
        _master = new ModbusMaster(_transport);
    }

    public async Task DisposeAsync()
    {
        await _slave.DisposeAsync();
        await _transport.DisposeAsync();
    }

    [Fact]
    public async Task ReadWrite_OverRtu()
    {
        await _master.WriteMultipleRegistersAsync(5, 10, new ushort[] { 1, 2, 3 });
        Assert.Equal(new ushort[] { 1, 2, 3 }, await _master.ReadHoldingRegistersAsync(5, 10, 3));
        await _master.WriteSingleCoilAsync(5, 0, true);
        Assert.True((await _master.ReadCoilsAsync(5, 0, 1))[0]);
    }

    [Fact]
    public async Task WrongAddress_Timeout()
    {
        await Assert.ThrowsAsync<ModbusTimeoutException>(() => _master.ReadHoldingRegistersAsync(7, 0, 1));
        Assert.Contains(_log, e => e.Direction == TrafficDirection.Error && e.Summary.Contains("Timeout"));
    }

    [Fact]
    public async Task LocalEcho_IsStripped()
    {
        _masterCh.LocalEcho = true;
        _store.WriteRegisters(DataArea.HoldingRegisters, 0, new ushort[] { 42 });
        Assert.Equal(42, (await _master.ReadHoldingRegistersAsync(5, 0, 1))[0]);
        Assert.True(_transport.EchoDetected);
        // FC06: respuesta idéntica a la petición, con eco presente
        await _master.WriteSingleRegisterAsync(5, 1, 7);
        Assert.Equal(7, _store.ReadRegisters(DataArea.HoldingRegisters, 1, 1)[0]);
    }

    [Fact]
    public async Task Fc06_WithoutEcho_AutoModeAcceptsIdenticalResponse()
    {
        await _master.WriteSingleRegisterAsync(5, 2, 99);
        Assert.False(_transport.EchoDetected);
        Assert.Equal(99, _store.ReadRegisters(DataArea.HoldingRegisters, 2, 1)[0]);
    }

    [Fact]
    public async Task CorruptedResponse_CrcError()
    {
        _slaveCh.Mangle = f => { var c = f.ToArray(); c[3] ^= 0x55; return c; };
        await Assert.ThrowsAsync<ModbusProtocolException>(() => _master.ReadHoldingRegistersAsync(5, 0, 2));
        Assert.Contains(_log, e => e.Direction == TrafficDirection.Error && e.Summary.Contains("CRC"));
        Assert.Equal(1, _master.Statistics.Snapshot().ProtocolErrors);
    }

    [Fact]
    public async Task GarbageBeforeResponse_IsRescued()
    {
        _slaveCh.Mangle = f => new byte[] { 0x00, 0xFF }.Concat(f).ToArray();
        _store.WriteRegisters(DataArea.HoldingRegisters, 0, new ushort[] { 0x1234 });
        Assert.Equal(0x1234, (await _master.ReadHoldingRegistersAsync(5, 0, 1))[0]);
        Assert.Contains(_log, e => e.Direction == TrafficDirection.Warning && e.Summary.Contains("basura"));
    }

    [Fact]
    public async Task SlaveException_OverRtu()
    {
        _slave.Processor.AddressLimit = 10;
        var ex = await Assert.ThrowsAsync<ModbusSlaveException>(() => _master.ReadHoldingRegistersAsync(5, 9, 2));
        Assert.Equal(2, ex.Code);
    }

    [Fact]
    public async Task Broadcast_NoResponse()
    {
        Assert.Null(await _transport.SendAsync(0, PduBuilder.WriteSingleRegister(3, 11)));
        await Task.Delay(50);
        Assert.Equal(11, _store.ReadRegisters(DataArea.HoldingRegisters, 3, 1)[0]);
    }

    [Fact]
    public async Task MapScanner_WorksOverRtu()
    {
        _slave.Processor.ValidMap.SetRanges(DataArea.HoldingRegisters, "0-9, 20-29");
        var sc = new RegisterMapScanner(_master, 5, new MapScanOptions { End = 39, BlockSize = 40, DelayMs = 0 });
        var r = await sc.ScanAsync(DataArea.HoldingRegisters, null, CancellationToken.None);
        Assert.Equal(new[] { (0, 9), (20, 29) }, r.Where(x => x.Status == MapStatus.Valid).Select(x => (x.Start, x.End)));
    }
}

public class RtuFramingTests
{
    [Fact]
    public void Split_SeparatesMergedFramesAndJunk()
    {
        var req = RtuFrame.Build(1, PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 0, 2));
        var resp = Crc16.Append(Hex.Parse("01 03 04 00 0A 00 0B"));
        var data = req.Concat(new byte[] { 0xFF }).Concat(resp).ToArray();
        var parts = RtuFraming.Split(data);
        Assert.Equal(3, parts.Count);
        Assert.True(parts[0].CrcOk); Assert.Equal(req, parts[0].Frame);
        Assert.False(parts[1].CrcOk);
        Assert.True(parts[2].CrcOk); Assert.Equal(resp, parts[2].Frame);
    }

    [Fact]
    public void Lengths()
    {
        Assert.Equal(9, RtuFraming.ResponseLength(Hex.Parse("01 03 04")));
        Assert.Equal(5, RtuFraming.ResponseLength(Hex.Parse("01 83")));
        Assert.Equal(13, RtuFraming.RequestLength(Hex.Parse("01 10 00 00 00 02 04")));
        Assert.Equal(-1, RtuFraming.RequestLength(Hex.Parse("01 10 00")));
    }

    [Fact]
    public void SerialSettings_Timing()
    {
        var s = new SerialSettings { BaudRate = 9600, Parity = Parity.Even };
        Assert.Equal(11, s.BitsPerChar);
        Assert.Equal(3.5 * 11000.0 / 9600, s.InterFrameMs, 3);
        Assert.Equal(1.75, new SerialSettings { BaudRate = 115200 }.InterFrameMs);
    }

    [Fact]
    public void Identify_Chips()
    {
        Assert.Equal("FTDI", SerialPortInfo.Identify(@"FTDIBUS\VID_0403+PID_6001+A10KX\0000", "USB Serial Port (COM3)", "FTDI").Chip);
        Assert.StartsWith("WCH", SerialPortInfo.Identify(@"USB\VID_1A86&PID_7523\5&1", "USB-SERIAL CH340 (COM5)", "wch.cn").Chip);
        Assert.Contains("Prolific", SerialPortInfo.Identify(@"USB\VID_067B&PID_2303\5", "Prolific USB-to-Serial (COM6)", "Prolific").Chip);
    }
}

public class RtuSnifferTests
{
    [Fact]
    public async Task CapturesRequestAndResponse()
    {
        var (tap, bus) = MemoryChannel.CreatePair();
        var sniffer = new RtuSniffer(tap) { EndOfFrameSilenceMs = 15 };
        var frames = new List<SniffedFrame>();
        sniffer.FrameCaptured += f => { lock (frames) frames.Add(f); };
        await sniffer.StartAsync();
        await bus.WriteAsync(RtuFrame.Build(1, PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 0, 1)));
        await Task.Delay(60);
        await bus.WriteAsync(Crc16.Append(Hex.Parse("01 03 02 00 2A")));
        await Task.Delay(60);
        await bus.WriteAsync(new byte[] { 0x01, 0x03, 0x02, 0x00 }); // trama cortada
        await Task.Delay(80);
        await sniffer.StopAsync();
        Assert.Equal(3, frames.Count);
        Assert.Equal(FrameRole.Request, frames[0].Role);
        Assert.Equal(FrameRole.Response, frames[1].Role);
        Assert.False(frames[2].CrcOk);
    }
}

public class RtuOverTcpTests
{
    [Fact]
    public async Task MasterRtuOverTcp()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () =>
        {
            using var c = await listener.AcceptTcpClientAsync();
            var s = c.GetStream();
            var buf = new byte[8];
            int got = 0;
            while (got < 8) got += await s.ReadAsync(buf.AsMemory(got));
            Assert.True(Crc16.Check(buf));
            var resp = Crc16.Append(Hex.Parse("03 03 02 01 F4"));
            await s.WriteAsync(resp.AsMemory(0, 3)); // llega fragmentado, como un conversor serie-Ethernet
            await Task.Delay(5);
            await s.WriteAsync(resp.AsMemory(3));
        });
        var t = new RtuTransport(new TcpByteChannel("127.0.0.1", port)) { TimeoutMs = 1000, Echo = EchoMode.Off };
        await t.ConnectAsync();
        var r = await new ModbusMaster(t).ReadHoldingRegistersAsync(3, 0, 1);
        Assert.Equal(500, r[0]);
        await serverTask;
        listener.Stop();
    }
}

public class SerialDetectTests
{
    [Fact]
    public async Task DetectsMatchingSettings()
    {
        var store = new DataStore();
        var (mCh, sCh) = MemoryChannel.CreatePair();
        var slave = new RtuSlaveServer(sCh, new SlaveProcessor(store));
        slave.UnitIds.Add(1);
        await slave.StartAsync();
        // Solo 19200 8E1 "conecta" con el esclavo; el resto queda mudo.
        IByteChannel Factory(IByteChannel c)
        {
            var st = ((SerialChannel)c).Settings;
            return st.BaudRate == 19200 && st.Parity == Parity.Even ? mCh : MemoryChannel.CreatePair().A;
        }
        var found = await SerialTools.DetectAsync(new SerialSettings(), 1, 0, new[] { 9600, 19200 },
            new[] { Parity.None, Parity.Even }, false, 100, true, null, CancellationToken.None, Factory);
        await slave.StopAsync();
        var r = Assert.Single(found);
        Assert.Equal(19200, r.BaudRate);
        Assert.Equal(Parity.Even, r.Parity);
    }
}
