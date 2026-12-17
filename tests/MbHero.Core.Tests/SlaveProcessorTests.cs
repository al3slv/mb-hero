using MbHero.Core.Protocol;
using MbHero.Core.Slave;
using Xunit;

namespace MbHero.Core.Tests;

public class SlaveProcessorTests
{
    private readonly DataStore _store = new();
    private SlaveProcessor P => new(_store) { AddressLimit = 100 };

    [Fact]
    public void ReadHolding_ReturnsValues()
    {
        _store.WriteRegisters(DataArea.HoldingRegisters, 10, new ushort[] { 1, 0xABCD });
        var resp = P.Process(PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 10, 2))!;
        Assert.Equal("03 04 00 01 AB CD", resp.ToString());
    }

    [Fact]
    public void OutOfRange_IllegalAddress()
    {
        var resp = P.Process(PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, 99, 2))!;
        Assert.True(resp.IsException);
        Assert.Equal((byte)ExceptionCode.IllegalDataAddress, resp.ExceptionCode);
    }

    [Fact]
    public void UnknownFunction_IllegalFunction()
    {
        var resp = P.Process(new ModbusPdu(new byte[] { 0x41, 0, 0 }))!;
        Assert.Equal("C1 01", resp.ToString());
    }

    [Fact]
    public void WriteSingleCoil_InvalidValue()
    {
        var resp = P.Process(new ModbusPdu(Hex.Parse("05 00 01 12 34")))!;
        Assert.Equal((byte)ExceptionCode.IllegalDataValue, resp.ExceptionCode);
    }

    [Fact]
    public void MaskWrite_Spec()
    {
        _store.WriteRegisters(DataArea.HoldingRegisters, 4, new ushort[] { 0x12 });
        P.Process(new ModbusPdu(Hex.Parse("16 00 04 00 F2 00 25")));
        Assert.Equal(0x17, _store.ReadRegisters(DataArea.HoldingRegisters, 4, 1)[0]);
    }

    [Fact]
    public void ReadWriteMultiple()
    {
        var resp = P.Process(new ModbusPdu(Hex.Parse("17 00 00 00 02 00 01 00 01 02 00 2A")))!;
        Assert.Equal("17 04 00 00 00 2A", resp.ToString());
    }
}
