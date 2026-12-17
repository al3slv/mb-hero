using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MbHero.Core.Profiles;

/// <summary>Lector mínimo de .xlsx (primera hoja, valores y textos), sin dependencias externas.</summary>
public static class XlsxReader
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static List<string[]> ReadFirstSheet(Stream xlsx)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read);
        var shared = new List<string>();
        var ss = zip.GetEntry("xl/sharedStrings.xml");
        if (ss != null)
        {
            using var s = ss.Open();
            foreach (var si in XDocument.Load(s).Root!.Elements(S + "si"))
                shared.Add(string.Concat(si.Descendants(S + "t").Select(t => t.Value)));
        }

        string sheetPath = "xl/worksheets/sheet1.xml";
        var wb = zip.GetEntry("xl/workbook.xml");
        var rels = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wb != null && rels != null)
        {
            using var ws = wb.Open();
            using var rs = rels.Open();
            var firstId = XDocument.Load(ws).Root!.Descendants(S + "sheet").FirstOrDefault()?.Attribute(R + "id")?.Value;
            var target = XDocument.Load(rs).Root!.Elements().FirstOrDefault(e => (string?)e.Attribute("Id") == firstId)?.Attribute("Target")?.Value;
            if (target != null) sheetPath = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
        }
        var sheet = zip.GetEntry(sheetPath) ?? throw new FormatException("No se encontró la primera hoja del archivo Excel.");
        using var sheetStream = sheet.Open();
        var rows = new List<string[]>();
        foreach (var row in XDocument.Load(sheetStream).Root!.Descendants(S + "row"))
        {
            var cells = new SortedDictionary<int, string>();
            int next = 0;
            foreach (var c in row.Elements(S + "c"))
            {
                var refAttr = (string?)c.Attribute("r");
                int col = refAttr != null ? ColumnIndex(refAttr) : next;
                next = col + 1;
                var type = (string?)c.Attribute("t");
                string value = type switch
                {
                    "s" => int.TryParse(c.Element(S + "v")?.Value, out var i) && i < shared.Count ? shared[i] : "",
                    "inlineStr" => string.Concat(c.Descendants(S + "t").Select(t => t.Value)),
                    _ => c.Element(S + "v")?.Value ?? "",
                };
                cells[col] = value;
            }
            if (cells.Count == 0) continue;
            var arr = new string[cells.Keys.Max() + 1];
            for (int i = 0; i < arr.Length; i++) arr[i] = cells.TryGetValue(i, out var v) ? v : "";
            rows.Add(arr);
        }
        return rows;
    }

    private static int ColumnIndex(string cellRef)
    {
        var letters = Regex.Match(cellRef, "^[A-Z]+").Value;
        int n = 0;
        foreach (var ch in letters) n = n * 26 + (ch - 'A' + 1);
        return n - 1;
    }
}
