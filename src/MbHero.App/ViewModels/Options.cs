using MbHero.Core.Protocol;
using MbHero.Core.Slave;

using MbHero.App.Localization;

namespace MbHero.App.ViewModels;

public sealed record Option<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

public static class Options
{
    public static IReadOnlyList<Option<FunctionCode>> ReadFunctions { get; } = new[]
    {
        new Option<FunctionCode>(Loc.T("01 Read Coils (0x)"), FunctionCode.ReadCoils),
        new Option<FunctionCode>(Loc.T("02 Read Discrete Inputs (1x)"), FunctionCode.ReadDiscreteInputs),
        new Option<FunctionCode>(Loc.T("03 Read Holding Registers (4x)"), FunctionCode.ReadHoldingRegisters),
        new Option<FunctionCode>(Loc.T("04 Read Input Registers (3x)"), FunctionCode.ReadInputRegisters),
    };

    public static IReadOnlyList<Option<FunctionCode>> WriteFunctions { get; } = new[]
    {
        new Option<FunctionCode>(Loc.T("05 Write Single Coil"), FunctionCode.WriteSingleCoil),
        new Option<FunctionCode>(Loc.T("06 Write Single Register"), FunctionCode.WriteSingleRegister),
        new Option<FunctionCode>(Loc.T("15 (0F) Write Multiple Coils"), FunctionCode.WriteMultipleCoils),
        new Option<FunctionCode>(Loc.T("16 (10) Write Multiple Registers"), FunctionCode.WriteMultipleRegisters),
    };

    public static IReadOnlyList<Option<DataFormat>> Formats { get; } = new[]
    {
        new Option<DataFormat>(Loc.T("Entero sin signo 16"), DataFormat.Unsigned16),
        new Option<DataFormat>(Loc.T("Entero con signo 16"), DataFormat.Signed16),
        new Option<DataFormat>(Loc.T("Hexadecimal"), DataFormat.Hex16),
        new Option<DataFormat>(Loc.T("Binario"), DataFormat.Binary16),
        new Option<DataFormat>(Loc.T("Sin signo 32"), DataFormat.Unsigned32),
        new Option<DataFormat>(Loc.T("Con signo 32"), DataFormat.Signed32),
        new Option<DataFormat>(Loc.T("Float 32 (IEEE 754)"), DataFormat.Float32),
        new Option<DataFormat>(Loc.T("ASCII"), DataFormat.Ascii),
    };

    public static IReadOnlyList<Option<WordOrder>> WordOrders { get; } = new[]
    {
        new Option<WordOrder>(Loc.T("ABCD (big-endian, estándar)"), WordOrder.ABCD),
        new Option<WordOrder>(Loc.T("CDAB (palabras invertidas)"), WordOrder.CDAB),
        new Option<WordOrder>(Loc.T("BADC (bytes invertidos)"), WordOrder.BADC),
        new Option<WordOrder>(Loc.T("DCBA (little-endian)"), WordOrder.DCBA),
    };

    public static IReadOnlyList<Option<DataArea>> Areas { get; } = new[]
    {
        new Option<DataArea>(Loc.T("Coils (0x)"), DataArea.Coils),
        new Option<DataArea>(Loc.T("Discrete Inputs (1x)"), DataArea.DiscreteInputs),
        new Option<DataArea>(Loc.T("Input Registers (3x)"), DataArea.InputRegisters),
        new Option<DataArea>(Loc.T("Holding Registers (4x)"), DataArea.HoldingRegisters),
    };
}
