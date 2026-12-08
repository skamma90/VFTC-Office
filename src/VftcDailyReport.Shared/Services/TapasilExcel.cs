using ClosedXML.Excel;
using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Shared.Services;

/// <summary>तपसिल tables as Excel files, laid out like the letter's table.</summary>
public static class TapasilExcel
{
    public sealed record Block(string Title, IReadOnlyList<TapasilRow> Rows);

    /// <summary>One sheet with one or more तपसिल blocks, <paramref name="gap"/> blank rows apart.</summary>
    public static byte[] Build(IReadOnlyList<Block> blocks, int gap = 4)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("तपसिल");
        var row = 1;
        foreach (var block in blocks)
        {
            row = WriteBlock(sheet, row, block) + gap + 1;
        }
        sheet.Column(1).Width = 7;
        sheet.Column(2).Width = 46;
        sheet.Columns(3, 5).Width = 12;
        sheet.Style.Font.FontName = "Kalimati";

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Writes a block starting at <paramref name="start"/>; returns its last row.</summary>
    private static int WriteBlock(IXLWorksheet sheet, int start, Block block)
    {
        sheet.Cell(start, 1).Value = "सि.नं.";
        sheet.Cell(start, 2).Value = "क्रियाकलाप/विवरण (संख्या)";
        sheet.Cell(start, 3).Value = block.Title;
        sheet.Range(start, 1, start + 1, 1).Merge();
        sheet.Range(start, 2, start + 1, 2).Merge();
        sheet.Range(start, 3, start, 5).Merge();
        sheet.Cell(start + 1, 3).Value = "नयाँ";
        sheet.Cell(start + 1, 4).Value = "नवीकरण";
        sheet.Cell(start + 1, 5).Value = "जम्मा";

        var r = start + 2;
        foreach (var line in block.Rows)
        {
            sheet.Cell(r, 1).Value = line.Sn;
            sheet.Cell(r, 2).Value = line.Name;
            sheet.Cell(r, 3).Value = line.Naya;
            sheet.Cell(r, 4).Value = line.Nabikaran;
            sheet.Cell(r, 5).Value = line.Total;
            r++;
        }
        sheet.Cell(r, 2).Value = "जम्मा";
        sheet.Cell(r, 3).Value = block.Rows.Sum(x => x.Naya);
        sheet.Cell(r, 4).Value = block.Rows.Sum(x => x.Nabikaran);
        sheet.Cell(r, 5).Value = block.Rows.Sum(x => x.Total);

        var header = sheet.Range(start, 1, start + 1, 5);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        header.Style.Alignment.WrapText = true;
        sheet.Range(r, 1, r, 5).Style.Font.Bold = true;
        sheet.Range(start + 2, 1, r, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sheet.Range(start + 2, 3, r, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var all = sheet.Range(start, 1, r, 5);
        all.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        all.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        return r;
    }

    /// <summary>A plain list of one module's records (records page export).</summary>
    public static byte[] RecordsList(ModuleDefinition module, IReadOnlyList<EntryDto> rows, Func<ModuleField, string> columnLabel)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet(module.Key);
        var headers = new List<string> { "मिति (BS)", "मिति (AD)", "समय" };
        headers.AddRange(module.Fields.Select(columnLabel));
        headers.AddRange(["जम्मा", "दर्ता गर्ने"]);
        for (var c = 0; c < headers.Count; c++) sheet.Cell(1, c + 1).Value = headers[c];
        sheet.Row(1).Style.Font.Bold = true;

        var r = 2;
        foreach (var e in rows)
        {
            var c = 1;
            sheet.Cell(r, c++).Value = OfficeDates.Bs(e.EntryDate);
            sheet.Cell(r, c++).Value = e.EntryDate.ToString("yyyy-MM-dd");
            sheet.Cell(r, c++).Value = OfficeDates.Time(e.CreatedAtUtc);
            foreach (var f in module.Fields) sheet.Cell(r, c++).Value = e.Get(f.Key);
            sheet.Cell(r, c++).Value = e.Total;
            sheet.Cell(r, c).Value = e.CreatedByName;
            r++;
        }
        sheet.Cell(r, 3).Value = "जम्मा";
        for (var i = 0; i < module.Fields.Count; i++)
            sheet.Cell(r, 4 + i).Value = rows.Sum(e => e.Get(module.Fields[i].Key));
        sheet.Cell(r, 4 + module.Fields.Count).Value = rows.Sum(e => e.Total);
        sheet.Row(r).Style.Font.Bold = true;
        sheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Every item's sums over a range: one row per field, and each item's total in bold.</summary>
    public static byte[] TotalsList(IReadOnlyList<ModuleDefinition> items, TotalsSummary totals,
        Func<ModuleDefinition, string> itemTitle, Func<ModuleDefinition, ModuleField, string> fieldLabel)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("जम्मा");
        sheet.Cell(1, 1).Value = $"मिति {OfficeDates.Bs(totals.From)} देखि {OfficeDates.Bs(totals.To)} सम्म";
        sheet.Row(1).Style.Font.Bold = true;
        string[] headers = ["क्र.सं.", "विवरण", "रेकर्ड", "शीर्षक", "जम्मा"];
        for (var c = 0; c < headers.Length; c++) sheet.Cell(2, c + 1).Value = headers[c];
        sheet.Row(2).Style.Font.Bold = true;

        var r = 3;
        var sn = 0;
        foreach (var m in items)
        {
            var t = totals[m.Key];
            sheet.Cell(r, 1).Value = ++sn;
            sheet.Cell(r, 2).Value = itemTitle(m);
            sheet.Cell(r, 3).Value = t.Records;
            foreach (var f in m.Fields)
            {
                sheet.Cell(r, 4).Value = fieldLabel(m, f);
                sheet.Cell(r, 5).Value = t.Get(f.Key);
                r++;
            }
            if (m.Fields.Count != 1)
            {
                sheet.Cell(r, 4).Value = "जम्मा";
                sheet.Cell(r, 5).Value = t.Total;
                sheet.Range(r, 4, r, 5).Style.Font.Bold = true;
                r++;
            }
        }
        sheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    public static string SafeFileName(string name) =>
        string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == '/' ? '-' : ch));
}
