using System.Net;
using MbHero.Core.Master;
using MbHero.Core.Profiles;
using MbHero.Core.Protocol;
using MbHero.Core.Slave;
using MbHero.Core.Transport;
using Xunit;

namespace MbHero.Core.Tests;

public class SimulatedSlaveTests
{
    private const string Csv = "Área;Dirección;Etiqueta;Formato;Escala;Unidad;Valor;Simulación\n" +
                               "3x;0;Caudal;float;1;m3/h;12.5;\n" +
                               "3x;2;Nivel;int16;0.1;%;45.6;\n" +
                               "4x;10;Consigna;uint16;1;;300;\n" +
                               "3x;20;Temperatura;float;1;°C;;seno 10 30 60\n" +
                               "0x;5;Bomba;;;;1;\n";

    private static SimulatedSlave FromCsv(string ids = "1")
    {
        var map = MapImporter.ImportCsv(Csv, oneBased: false);
        Assert.Empty(map.Warnings);
        var s = new SimulatedSlave { Name = "Caudalímetro", UnitIds = ids };
        s.LoadMap(map.Entries);
        return s;
    }

    [Fact]
    public void Import_ReadsValueAndSimColumns()
    {
        var map = MapImporter.ImportCsv(Csv, false);
        Assert.Equal("12.5", map.Entries[0].Value);
        Assert.Equal("seno 10 30 60", map.Entries[3].Sim);
        Assert.Equal(DataFormat.Signed16, map.Entries[1].Format);
    }

    [Fact]
    public void InitialValues_AreWrittenInEngineeringUnits()
    {
        var s = FromCsv();
        var ir = s.Store.ReadRegisters(DataArea.InputRegisters, 0, 3);
        Assert.Equal(12.5f, DataConverter.ToFloat(ir[0], ir[1], WordOrder.ABCD));
        Assert.Equal(456, ir[2]);
        Assert.Equal(300, s.Store.ReadRegisters(DataArea.HoldingRegisters, 10, 1)[0]);
        Assert.True(s.Store.ReadBits(DataArea.Coils, 5, 1)[0]);
        Assert.Equal("45.6", s.ReadValue(s.Map[1]));
    }

    [Theory]
    [InlineData("rampa 0 100 10", 5, 50)]
    [InlineData("seno 10 30 60", 15, 30)]
    [InlineData("triangulo 0 100 10", 5, 100)]
    [InlineData("alternar 2", 3, 1)]
    [InlineData("contador", 7, 7)]
    public void Patterns_Evaluate(string text, double t, double expected)
    {
        var p = SimPattern.Parse(text)!;
        Assert.Equal(expected, p.Evaluate(t, new Random(1)), 6);
    }

    [Fact]
    public void Step_UpdatesSimulatedValues()
    {
        var s = FromCsv();
        s.Step(15);
        var r = s.Store.ReadRegisters(DataArea.InputRegisters, 20, 2);
        Assert.Equal(30f, DataConverter.ToFloat(r[0], r[1], WordOrder.ABCD), 3);
    }

    [Fact]
    public void FileRoundTrip_KeepsMapAndEditedValues()
    {
        var s = FromCsv("7");
        s.OnlyMapped = true;
        s.Store.WriteRegisters(DataArea.HoldingRegisters, 10, new ushort[] { 555 });
        var file = new SimulationFile { Slaves = { SimulationFile.From(s) } };
        var path = Path.Combine(Path.GetTempPath(), $"mbsim_{Guid.NewGuid():N}.mbsim");
        try
        {
            file.Save(path);
            var back = SimulationFile.ToSlave(SimulationFile.Load(path).Slaves[0]);
            Assert.Equal("Caudalímetro", back.Name);
            Assert.Equal("7", back.UnitIds);
            Assert.True(back.OnlyMapped);
            Assert.Equal(555, back.Store.ReadRegisters(DataArea.HoldingRegisters, 10, 1)[0]);
            Assert.Equal("seno 10 30 60", back.Map[3].Sim);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Router_ServesSeveralSlavesOnOnePort()
    {
        var a = FromCsv("1");
        var b = new SimulatedSlave { Name = "Otro", UnitIds = "2-3" };
        b.Store.WriteRegisters(DataArea.HoldingRegisters, 10, new ushort[] { 99 });
        a.OnlyMapped = true;
        var router = new SlaveRouter();
        router.Set(new[] { (a.ParsedIds(), a.Processor), (b.ParsedIds(), b.Processor) });

        await using var server = new TcpSlaveServer(a.Processor) { BindAddress = IPAddress.Loopback, Port = 0, Router = router };
        server.Start();
        await using var t = new TcpTransport("127.0.0.1", server.LocalPort) { TimeoutMs = 400 };
        await t.ConnectAsync();
        var m = new ModbusMaster(t);

        Assert.Equal(300, (await m.ReadHoldingRegistersAsync(1, 10, 1))[0]);
        Assert.Equal(99, (await m.ReadHoldingRegistersAsync(3, 10, 1))[0]);
        // Solo direcciones del mapa: la 11 no existe en el equipo 1, pero sí en el 2.
        var ex = await Assert.ThrowsAsync<ModbusSlaveException>(() => m.ReadHoldingRegistersAsync(1, 11, 1));
        Assert.Equal((byte)ExceptionCode.IllegalDataAddress, ex.Code);
        Assert.Equal(0, (await m.ReadHoldingRegistersAsync(2, 11, 1))[0]);
        // ID sin esclavo: no responde
        await Assert.ThrowsAsync<ModbusTimeoutException>(() => m.ReadHoldingRegistersAsync(9, 0, 1));
    }

    [Fact]
    public void Router_RejectsDuplicateIds()
    {
        var r = new SlaveRouter();
        Assert.Throws<InvalidOperationException>(() =>
            r.Set(new[] { ((IReadOnlyCollection<byte>)new byte[] { 1 }, new SlaveProcessor(new DataStore())), (new byte[] { 1 }, new SlaveProcessor(new DataStore())) }));
    }

    [Fact]
    public void ExportCsv_WithValues_RoundTrips()
    {
        var s = FromCsv();
        var csv = MapImporter.ExportCsv(s.Map, false, withValues: true);
        var back = MapImporter.ImportCsv(csv, false).Entries;
        Assert.Equal(s.Map.Count, back.Count);
        Assert.Equal(DataFormat.Signed16, back[1].Format);
        Assert.Equal("seno 10 30 60", back[3].Sim);
        Assert.Equal("300", back[2].Value);
    }
}
