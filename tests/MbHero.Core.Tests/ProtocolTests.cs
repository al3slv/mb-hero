using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using Xunit;

namespace MbHero.Core.Tests;

public class ProtocolTests
{
    [Fact]
    public void Crc16_KnownFrame()
    {
        // 01 03 00 00 00 0A -> CRC C5 CD
        var f = Crc16.Append(Hex.Parse("01 03 00 00 00 0A"));
        Assert.Equal("01 03 00 00 00 0A C5 CD", Hex.ToHex(f));
        Assert.True(Crc16.Check(f));
        f[3] ^= 1;
        Assert.False(Crc16.Check(f));
    }

    [Theory]
    [InlineData("01 03 00 6B", new byte[] { 1, 3, 0, 0x6B })]
    [InlineData("0x01,0x03", new byte[] { 1, 3 })]
    [InlineData("0103006B", new byte[] { 1, 3, 0, 0x6B })]
    public void Hex_Parse(string s, byte[] expected) => Assert.Equal(expected, Hex.Parse(s));

    [Fact]
    public void Mbap_BuildAdu()
    {
        var adu = MbapHeader.BuildAdu(0x1234, 7, PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 100, 2));
        Assert.Equal("12 34 00 00 00 06 07 03 00 64 00 02", Hex.ToHex(adu));
    }

    [Fact]
    public void ReadRequest_RejectsTooMany()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 0, 126));
        Assert.Throws<ArgumentOutOfRangeException>(() => PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 65535, 2));
    }

    [Fact]
    public void Bits_PackUnpack()
    {
        var bits = new[] { true, false, true, true, false, false, true, true, true, false };
        var packed = PduBuilder.PackBits(bits);
        Assert.Equal(new byte[] { 0xCD, 0x01 }, packed);
        Assert.Equal(bits, PduBuilder.UnpackBits(packed, bits.Length));
    }

    [Theory]
    [InlineData(WordOrder.ABCD, 0x4048, 0xF5C3)]
    [InlineData(WordOrder.CDAB, 0xF5C3, 0x4048)]
    [InlineData(WordOrder.BADC, 0x4840, 0xC3F5)]
    [InlineData(WordOrder.DCBA, 0xC3F5, 0x4840)]
    public void Float_WordOrders(WordOrder order, int r0, int r1)
    {
        Assert.Equal(3.14f, DataConverter.ToFloat((ushort)r0, (ushort)r1, order));
        Assert.Equal(((ushort)r0, (ushort)r1), DataConverter.FromFloat(3.14f, order));
    }

    [Fact]
    public void DataConverter_ParseAndFormat()
    {
        Assert.Equal(new ushort[] { 0xFFFF }, DataConverter.Parse("-1", DataFormat.Signed16, WordOrder.ABCD));
        Assert.Equal("-2", DataConverter.Format(0xFFFE, 0, DataFormat.Signed16, WordOrder.ABCD));
        Assert.Equal("0x00FF", DataConverter.Format(255, 0, DataFormat.Hex16, WordOrder.ABCD));
        var regs = DataConverter.Parse("100000", DataFormat.Unsigned32, WordOrder.CDAB);
        Assert.Equal("100000", DataConverter.Format(regs[0], regs[1], DataFormat.Unsigned32, WordOrder.CDAB));
        Assert.Equal(new ushort[] { 0x4142 }, DataConverter.Parse("AB", DataFormat.Ascii, WordOrder.ABCD));
    }

    [Fact]
    public void Parser_ThrowsSlaveException()
    {
        var req = PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 0, 1);
        var ex = Assert.Throws<ModbusSlaveException>(() => PduParser.ParseRegisters(req, new ModbusPdu(new byte[] { 0x83, 0x02 })));
        Assert.Equal(2, ex.Code);
    }

    [Fact]
    public void Parser_DetectsBadByteCount()
    {
        var req = PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 0, 2);
        Assert.Throws<ModbusProtocolException>(() => PduParser.ParseRegisters(req, new ModbusPdu(new byte[] { 0x03, 0x02, 0, 1 })));
    }

    [Fact]
    public void Analyzer_TcpRequest()
    {
        var a = FrameAnalyzer.Analyze(Hex.Parse("00 01 00 00 00 06 11 03 00 6B 00 03"));
        Assert.Equal(FrameType.Tcp, a.DetectedType);
        Assert.Equal(FrameRole.Request, a.DetectedRole);
        Assert.True(a.IsValid);
        Assert.Contains(a.Fields, f => f.Field == "Dirección inicial" && f.Meaning.StartsWith("107"));
    }

    [Fact]
    public void Analyzer_RtuResponseAndBadCrc()
    {
        var good = Crc16.Append(Hex.Parse("11 03 06 AE 41 56 52 43 40"));
        var a = FrameAnalyzer.Analyze(good);
        Assert.Equal(FrameType.Rtu, a.DetectedType);
        Assert.Equal(FrameRole.Response, a.DetectedRole);
        Assert.True(a.IsValid);

        good[^1] ^= 0xFF;
        var b = FrameAnalyzer.Analyze(good, FrameType.Rtu);
        Assert.False(b.IsValid);
        Assert.Contains(b.Errors, e => e.Contains("CRC"));
    }

    [Fact]
    public void Analyzer_Exception()
    {
        var a = FrameAnalyzer.Analyze(Hex.Parse("00 05 00 00 00 03 01 83 02"));
        Assert.Equal(FrameRole.Response, a.DetectedRole);
        Assert.Contains(a.Fields, f => f.Field == "Código excepción" && f.Meaning.StartsWith("02"));
    }
}

public class EngineeringTests
{
    [Fact]
    public void ScaleRoundTrip()
    {
        // 23.5 °C con escala 0.1 -> raw 235
        Assert.Equal(new ushort[] { 235 }, DataConverter.FromEngineering(23.5, 0.1, 0, DataFormat.Unsigned16, WordOrder.ABCD));
        Assert.Equal(new ushort[] { unchecked((ushort)-50) }, DataConverter.FromEngineering(-5, 0.1, 0, DataFormat.Signed16, WordOrder.ABCD));
        Assert.Equal(-50, DataConverter.ToNumber(unchecked((ushort)-50), 0, DataFormat.Signed16, WordOrder.ABCD));
        var f = DataConverter.FromEngineering(1.5, 1, 0, DataFormat.Float32, WordOrder.CDAB);
        Assert.Equal(1.5, DataConverter.ToNumber(f[0], f[1], DataFormat.Float32, WordOrder.CDAB));
        Assert.Throws<OverflowException>(() => DataConverter.FromEngineering(70000, 1, 0, DataFormat.Unsigned16, WordOrder.ABCD));
    }
}
