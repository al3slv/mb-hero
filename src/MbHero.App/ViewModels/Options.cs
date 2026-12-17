using MbHero.Core.Protocol;
using MbHero.Core.Slave;

namespace MbHero.App.ViewModels;

public sealed record Option<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

public static class Options
{
    public static IReadOnlyList<Option<FunctionCode>> ReadFunctions { get; } = new[]
    {
        new Option<FunctionCode>("01 Read Coils (0x)", FunctionCode.ReadCoils),
        new Option<FunctionCode>("02 Read Discrete Inputs (1x)", FunctionCode.ReadDiscreteInputs),
        new Option<FunctionCode>("03 Read Holding Registers (4x)", FunctionCode.ReadHoldingRegisters),
        new Option<FunctionCode>("04 Read Input Registers (3x)", FunctionCode.ReadInputRegisters),
    };

    public static IReadOnlyList<Option<FunctionCode>> WriteFunctions { get; } = new[]
    {
        new Option<FunctionCode>("05 Write Single Coil", FunctionCode.WriteSingleCoil),
        new Option<FunctionCode>("06 Write Single Register", FunctionCode.WriteSingleRegister),
        new Option<FunctionCode>("15 (0F) Write Multiple Coils", FunctionCode.WriteMultipleCoils),
        new Option<FunctionCode>("16 (10) Write Multiple Registers", FunctionCode.WriteMultipleRegisters),
    };

    public static IReadOnlyList<Option<DataFormat>> Formats { get; } = new[]
    {
        new Option<DataFormat>("Entero sin signo 16", DataFormat.Unsigned16),
        new Option<DataFormat>("Entero con signo 16", DataFormat.Signed16),
        new Option<DataFormat>("Hexadecimal", DataFormat.Hex16),
        new Option<DataFormat>("Binario", DataFormat.Binary16),
        new Option<DataFormat>("Sin signo 32", DataFormat.Unsigned32),
        new Option<DataFormat>("Con signo 32", DataFormat.Signed32),
        new Option<DataFormat>("Float 32 (IEEE 754)", DataFormat.Float32),
        new Option<DataFormat>("ASCII", DataFormat.Ascii),
    };

    public static IReadOnlyList<Option<WordOrder>> WordOrders { get; } = new[]
    {
        new Option<WordOrder>("ABCD (big-endian, estándar)", WordOrder.ABCD),
        new Option<WordOrder>("CDAB (palabras invertidas)", WordOrder.CDAB),
        new Option<WordOrder>("BADC (bytes invertidos)", WordOrder.BADC),
        new Option<WordOrder>("DCBA (little-endian)", WordOrder.DCBA),
    };

    public static IReadOnlyList<Option<DataArea>> Areas { get; } = new[]
    {
        new Option<DataArea>("Coils (0x)", DataArea.Coils),
        new Option<DataArea>("Discrete Inputs (1x)", DataArea.DiscreteInputs),
        new Option<DataArea>("Input Registers (3x)", DataArea.InputRegisters),
        new Option<DataArea>("Holding Registers (4x)", DataArea.HoldingRegisters),
    };
}
