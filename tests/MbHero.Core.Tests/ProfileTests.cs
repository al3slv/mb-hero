using System.IO.Compression;
using System.Text;
using MbHero.Core.Profiles;
using MbHero.Core.Protocol;
using MbHero.Core.Slave;
using Xunit;

namespace MbHero.Core.Tests;

public class ProfileTests
{
    [Fact]
    public void Profile_JsonRoundTrip()
    {
        var p = new DeviceProfile { Name = "Medidor" };
        p.Connection.Kind = "Rtu";
        p.Connection.Serial.BaudRate = 2400;
        p.Blocks.Add(new BlockProfile { Function = 4, Start = 0, Quantity = 2, Format = "Float32", Rows = { new RowProfile { Address = 0, Label = "Tensión", Unit = "V", AlarmHigh = 250 } } });
        var back = DeviceProfile.FromJson(p.ToJson());
        Assert.Equal("Rtu", back.Connection.Kind);
        Assert.Equal(2400, back.Connection.Serial.BaudRate);
        Assert.Equal("Tensión", back.Blocks[0].Rows[0].Label);
        Assert.Equal(250, back.Blocks[0].Rows[0].AlarmHigh);
    }

    [Fact]
    public void Csv_ModiconAndColumns()
    {
        var csv = "Dirección;Descripción;Tipo de dato;Escala;Unidad\r\n40001;Temperatura;INT16;0,1;°C\r\n30005;Caudal;FLOAT;1;m3/h\r\n10002;Marcha;;;\r\nxx;malo;;;\r\n";
        var r = MapImporter.ImportCsv(csv, false);
        Assert.Equal(3, r.Entries.Count);
        Assert.Single(r.Warnings);
        Assert.Equal(new MapEntry(DataArea.HoldingRegisters, 0, "Temperatura", DataFormat.Signed16, 0.1, 0, "°C", -1, null), r.Entries[0]);
        Assert.Equal(DataArea.InputRegisters, r.Entries[1].Area);
        Assert.Equal(4, r.Entries[1].Address);
        Assert.Equal(DataFormat.Float32, r.Entries[1].Format);
        Assert.Equal(DataArea.DiscreteInputs, r.Entries[2].Area);
        Assert.Equal(1, r.Entries[2].Address);
    }

    [Fact]
    public void Csv_AreaColumnAndOneBased()
    {
        var csv = "area,address,name,format,order\nHR,1,A,uint32,CDAB\nIR,10,B,,\n";
        var r = MapImporter.ImportCsv(csv, true);
        Assert.Equal(0, r.Entries[0].Address);
        Assert.Equal(WordOrder.CDAB, r.Entries[0].WordOrder);
        Assert.Equal(DataArea.InputRegisters, r.Entries[1].Area);
        Assert.Equal(9, r.Entries[1].Address);
    }

    [Fact]
    public void PlanBlocks_GroupsNearby()
    {
        var e = new[]
        {
            new MapEntry(DataArea.HoldingRegisters, 0, "a", DataFormat.Unsigned16, 1, 0, "", -1, null),
            new MapEntry(DataArea.HoldingRegisters, 1, "b", DataFormat.Float32, 1, 0, "", -1, null),
            new MapEntry(DataArea.HoldingRegisters, 10, "c", DataFormat.Unsigned16, 1, 0, "", -1, null),
            new MapEntry(DataArea.InputRegisters, 5, "d", DataFormat.Unsigned16, 1, 0, "", -1, null),
        };
        var tight = MapImporter.PlanBlocks(e, maxGap: 0);
        Assert.Equal(3, tight.Count);
        Assert.Equal((DataArea.HoldingRegisters, 0, 3), (tight[0].Area, tight[0].Start, tight[0].Quantity));
        var loose = MapImporter.PlanBlocks(e, maxGap: 10);
        Assert.Equal(2, loose.Count);
        Assert.Equal(11, loose[0].Quantity);
    }

    [Fact]
    public void Xlsx_ReadsSharedStringsAndNumbers()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                w.Write(xml);
            }
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Add("xl/sharedStrings.xml", $"<sst xmlns=\"{ns}\"><si><t>Dirección</t></si><si><t>Etiqueta</t></si><si><t>Presión</t></si></sst>");
            Add("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{ns}\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\"><v>40010</v></c><c r=\"B2\" t=\"s\"><v>2</v></c></row>" +
                "</sheetData></worksheet>");
        }
        ms.Position = 0;
        var rows = XlsxReader.ReadFirstSheet(ms);
        var r = MapImporter.Import(rows, false);
        Assert.Equal(9, r.Entries.Single().Address);
        Assert.Equal("Presión", r.Entries.Single().Label);
    }

    [Fact]
    public void DataLog_WritesHeaderAndRotatesOnColumnChange()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mbhero_log_" + Guid.NewGuid().ToString("N"));
        using (var w = new DataLogWriter(dir, "log"))
        {
            var t = new DateTime(2026, 1, 2, 3, 4, 5);
            w.Write(t, new[] { ("A", "1"), ("B", "2") });
            w.Write(t.AddSeconds(1), new[] { ("A", "3"), ("B", "4") });
            w.Write(t.AddSeconds(2), new[] { ("A", "5") });
            Assert.Equal(3, w.RowsWritten);
        }
        var files = Directory.GetFiles(dir).OrderBy(f => f.Length).ToArray();
        Assert.Equal(2, files.Length);
        var lines = File.ReadAllLines(files[0]);
        Assert.Equal("Fecha;Hora;\"A\";\"B\"", lines[0]);
        Assert.Equal(3, lines.Length);
        Directory.Delete(dir, true);
    }
}
