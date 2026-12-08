using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NepaliTools.Dates;
using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Shared.Services;

/// <summary>
/// The office's hand-kept "Progress Records" workbook (.xlsm / .xlsx), sheet "All Data": one row per day,
/// 21 columns. Read to find which days are missing (either side), and appended to without disturbing anything else.
/// </summary>
/// <remarks>
/// Appending never re-saves the workbook through an Excel library: that would rewrite every sheet and can drop
/// things a library doesn't model (data-validation extensions, dynamic-array formulas, macros). Instead only the
/// "All Data" worksheet XML (and its table's range) is changed, by inserting text; every other part of the file
/// is copied as it was.
/// </remarks>
public static partial class ProgressRecordsWorkbook
{
    public const string AllDataSheet = "All Data";

    /// <summary>Month names exactly as typed in the sheet's Month column (index + 1 = BS month).</summary>
    public static readonly string[] BsMonths =
        ["वैशाख", "जेठ", "असार", "साउन", "भाद्र", "असोज", "कार्तिक", "मंसिर", "पुष", "माघ", "फागुन", "चैत्र"];

    private const int ColumnCount = 21;
    private static readonly XNamespace Ss = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace PkgRels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace DocRels = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public sealed record SheetRow(int RowNumber, object?[] Cells, DateOnly? Date);

    public sealed record ReadResult(IReadOnlyList<SheetRow> Rows, IReadOnlySet<DateOnly> Dates);

    #region Reading

    /// <summary>Reads the "All Data" rows. Throws <see cref="AppException"/> if the sheet isn't there.</summary>
    public static ReadResult Read(byte[] workbook)
    {
        using var zip = OpenZip(workbook, ZipArchiveMode.Read);
        var sheetPath = FindAllDataPath(zip);
        var shared = ReadSharedStrings(zip);
        var doc = LoadXml(zip, sheetPath);

        var rows = new List<SheetRow>();
        var dates = new HashSet<DateOnly>();
        foreach (var rowEl in doc.Descendants(Ss + "row"))
        {
            var rowNumber = (int?)rowEl.Attribute("r") ?? 0;
            if (rowNumber <= 1) continue; // header
            var cells = new object?[ColumnCount];
            foreach (var c in rowEl.Elements(Ss + "c"))
            {
                var col = ColumnIndex((string?)c.Attribute("r"));
                if (col is < 0 or >= ColumnCount) continue;
                cells[col] = CellValue(c, shared);
            }
            var date = ToDate(cells[1], cells[2], cells[3]);
            if (date is { } d) dates.Add(d);
            rows.Add(new SheetRow(rowNumber, cells, date));
        }
        return new ReadResult(rows, dates);
    }

    /// <summary>The AD date of a row's Year / Month name / Day cells, or null if they don't make a date.</summary>
    public static DateOnly? ToDate(object? year, object? monthName, object? day)
    {
        if (Num(year) is not { } y || Num(day) is not { } d || monthName is null) return null;
        var m = Array.IndexOf(BsMonths, monthName.ToString()!.Trim()) + 1;
        if (m == 0) return null;
        return NepaliDate.TryCreate((int)y, m, (int)d, out var bs) ? bs.ToDateOnly() : null;
    }

    private static object? CellValue(XElement c, IReadOnlyList<string> shared)
    {
        var type = (string?)c.Attribute("t");
        var v = c.Element(Ss + "v")?.Value;
        return type switch
        {
            "s" when int.TryParse(v, out var i) && i < shared.Count => shared[i],
            "inlineStr" => string.Concat(c.Descendants(Ss + "t").Select(t => t.Value)),
            "str" or "e" => v,
            "b" => v == "1",
            _ when v is null => null,
            _ => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : v,
        };
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return [];
        using var s = entry.Open();
        var doc = XDocument.Load(s);
        return doc.Root!.Elements(Ss + "si")
            .Select(si => string.Concat(si.Descendants(Ss + "t").Select(t => t.Value)))
            .ToList();
    }

    #endregion

    #region The column layout

    /// <summary>Numbers of a cell (text digits, Devanagari digits and real numbers all count).</summary>
    public static double? Num(object? value) => value switch
    {
        null => null,
        double d => d,
        bool => null,
        _ => double.TryParse(NepaliText.ToEnglishDigits(value.ToString()!.Trim()), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var n) ? n : null,
    };

    /// <summary>
    /// One "All Data" row for a day. Columns: SN, Year, Month, Day, fitness (नयाँ, नवीकरण, प्रतिलिपि), pollution
    /// (pass, fail), route permit (नयाँ, नवीकरण, परिवर्तन, प्रतिलिपि, सरूवा सहमति), registration (नयाँ, थप,
    /// नवीकरण), road worthiness, स्तर कायम (नयाँ, नवीकरण), revenue. परिवर्तन / सरूवा सहमति have no source in the app
    /// and are written as 0; revenue is left blank when there is none.
    /// </summary>
    public static object[] BuildRow(int sn, DateOnly date, TotalsSummary t)
    {
        var bs = date.ToNepaliDate();
        var revenue = t.Sum("revenue", "amount");
        return
        [
            sn, bs.Year, BsMonths[bs.Month - 1], bs.Day,
            t.Sum("fitness", "naya"), t.Sum("fitness", "nabikaran"), t.Sum("fitness", "pratilipi"),
            t.Sum("pollution", "pass"), t.Sum("pollution", "fail"),
            t.Sum("routePermit", "naya"), t.Sum("routePermit", "nabikaran"), 0, t.Sum("routePermit", "pratilipi"), 0,
            t.Sum("transportRegistration", "naya"), t.Sum("transportRegistration", "thap"), t.Sum("transportRegistration", "nabikaran"),
            t.Sum("roadworthiness", "count"),
            t.Sum("starkayam", "naya"), t.Sum("starkayam", "nabikaran"),
            revenue == 0 ? "" : revenue,
        ];
    }

    /// <summary>
    /// The reverse of <see cref="BuildRow"/>: what to record for each module from a typed-in row. A module is left
    /// out when all its numbers are zero, as staff wouldn't submit an empty form.
    /// </summary>
    public static Dictionary<string, Dictionary<string, decimal?>> ToModuleValues(object?[] cells)
    {
        decimal N(int i) => i < cells.Length && Num(cells[i]) is { } n ? (decimal)n : 0;
        var result = new Dictionary<string, Dictionary<string, decimal?>>();

        void Add(string module, params (string Field, int Col)[] fields)
        {
            if (fields.Any(f => N(f.Col) > 0))
                result[module] = fields.ToDictionary(f => f.Field, f => (decimal?)N(f.Col));
        }

        Add("fitness", ("naya", 4), ("nabikaran", 5), ("pratilipi", 6));
        Add("pollution", ("pass", 7), ("fail", 8));
        Add("routePermit", ("naya", 9), ("nabikaran", 10), ("pratilipi", 12));
        Add("transportRegistration", ("naya", 14), ("thap", 15), ("nabikaran", 16));
        Add("roadworthiness", ("count", 17));
        Add("starkayam", ("naya", 18), ("nabikaran", 19));
        Add("revenue", ("amount", 20));
        return result;
    }

    /// <summary>Whether a typed-in row has any number to import (columns E onwards).</summary>
    public static bool HasData(object?[] cells) => cells.Skip(4).Any(v => Num(v) > 0);

    #endregion

    #region Appending

    /// <summary>
    /// Adds one row per day after the sheet's last row, extends the "Data" table over them and asks Excel to
    /// recalculate on open. Returns the new file; the input is not changed.
    /// </summary>
    public static byte[] AppendRows(byte[] workbook, IReadOnlyList<(DateOnly Date, TotalsSummary Totals)> days)
    {
        var output = new MemoryStream();
        output.Write(workbook);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            var sheetPath = FindAllDataPath(zip);
            var xmlText = ReadText(zip, sheetPath);
            var doc = XDocument.Parse(xmlText);
            var sheetData = doc.Descendants(Ss + "sheetData").FirstOrDefault()
                ?? throw new AppException("Error_ExcelBroken");

            var lastRow = sheetData.Elements(Ss + "row").LastOrDefault();
            var lastRowNum = (int?)lastRow?.Attribute("r") ?? 1;
            var spans = (string?)lastRow?.Attribute("spans") ?? "1:21";

            // The last row's styles (so new rows look the same) and its SN (so the count carries on).
            var styleByCol = new Dictionary<string, string>();
            var lastSn = 0;
            foreach (var c in lastRow?.Elements(Ss + "c") ?? [])
            {
                var col = ColumnLetters((string?)c.Attribute("r"));
                if ((string?)c.Attribute("s") is { } s) styleByCol[col] = s;
                if (col == "A" && int.TryParse(c.Element(Ss + "v")?.Value, out var sn)) lastSn = sn;
            }

            var table = FindTable(zip, sheetPath, xmlText);

            var rowsXml = new StringBuilder();
            for (var i = 0; i < days.Count; i++)
            {
                var rowNum = lastRowNum + 1 + i;
                var values = BuildRow(lastSn + 1 + i, days[i].Date, days[i].Totals);
                rowsXml.Append($"<row r=\"{rowNum}\" spans=\"{spans}\">");
                for (var col = 0; col < values.Length; col++)
                {
                    var letter = ColumnName(col + 1);
                    var cellRef = $"{letter}{rowNum}";
                    var style = styleByCol.TryGetValue(letter, out var st) ? $" s=\"{st}\"" : "";
                    var value = values[col];
                    if (col == 0 && table?.SnFormula is { } formula)
                    {
                        // SN is the table's calculated column: write its formula, not a typed number.
                        rowsXml.Append($"<c r=\"{cellRef}\"{style} cm=\"1\"><f t=\"array\" ref=\"{cellRef}\">{Escape(formula)}</f><v>{value}</v></c>");
                    }
                    else if (value is string text)
                    {
                        if (text.Length > 0)
                            rowsXml.Append($"<c r=\"{cellRef}\"{style} t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");
                    }
                    else
                    {
                        rowsXml.Append($"<c r=\"{cellRef}\"{style}><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>");
                    }
                }
                rowsXml.Append("</row>");
            }

            var newLast = lastRowNum + days.Count;
            var updated = ReplaceFirst(xmlText, "</sheetData>", rowsXml + "</sheetData>");
            updated = DimensionRegex().Replace(updated, m => $"{m.Groups[1].Value}{newLast}{m.Groups[2].Value}", 1);
            WriteText(zip, sheetPath, updated);

            if (table is not null)
            {
                var oldRange = $"ref=\"{table.StartCol}1:{table.EndCol}{table.LastRow}\"";
                var newRange = $"ref=\"{table.StartCol}1:{table.EndCol}{newLast}\"";
                WriteText(zip, table.Path, table.Xml.Replace(oldRange, newRange));
            }

            ForceRecalcOnLoad(zip);
        }
        return output.ToArray();
    }

    private sealed record TableInfo(string Path, string Xml, string StartCol, string EndCol, int LastRow, string? SnFormula);

    /// <summary>
    /// "All Data" is an Excel table named "Data" whose SN column is calculated. New rows must be inside the table,
    /// or formulas built on it (FILTER(Data[...]) on "Selective Data", UNIQUE(Data[SN]) on "Months") miss them.
    /// </summary>
    private static TableInfo? FindTable(ZipArchive zip, string sheetPath, string sheetXml)
    {
        var parts = TablePartsRegex().Match(sheetXml);
        if (!parts.Success) return null;
        var rId = RelIdRegex().Match(parts.Value);
        if (!rId.Success) return null;

        var dir = sheetPath[..sheetPath.LastIndexOf('/')];
        var relsPath = $"{dir}/_rels/{sheetPath[(sheetPath.LastIndexOf('/') + 1)..]}.rels";
        if (zip.GetEntry(relsPath) is null) return null;
        var target = LoadXml(zip, relsPath).Descendants(PkgRels + "Relationship")
            .FirstOrDefault(r => (string?)r.Attribute("Id") == rId.Groups[1].Value)?.Attribute("Target")?.Value;
        if (target is null) return null;

        var tablePath = ResolvePath(dir, target);
        if (zip.GetEntry(tablePath) is null) return null;
        var xml = ReadText(zip, tablePath);
        var refMatch = TableRefRegex().Match(xml);
        if (!refMatch.Success) return null;
        var sn = SnFormulaRegex().Match(xml);
        return new TableInfo(tablePath, xml, refMatch.Groups[1].Value, refMatch.Groups[2].Value,
            int.Parse(refMatch.Groups[3].Value), sn.Success ? System.Net.WebUtility.HtmlDecode(sn.Groups[1].Value) : null);
    }

    /// <summary>Our edit bypasses Excel's own change tracking, so cached formula results must be recalculated.</summary>
    private static void ForceRecalcOnLoad(ZipArchive zip)
    {
        const string path = "xl/workbook.xml";
        var xml = ReadText(zip, path);
        if (FullCalcRegex().IsMatch(xml)) return;
        xml = xml.Contains("<calcPr")
            ? CalcPrRegex().Replace(xml, m => $"<calcPr{m.Groups[1].Value} fullCalcOnLoad=\"1\"/>", 1)
            : ReplaceFirst(xml, "</workbook>", "<calcPr fullCalcOnLoad=\"1\"/></workbook>");
        WriteText(zip, path, xml);
    }

    #endregion

    #region Zip / XML helpers

    private static ZipArchive OpenZip(byte[] bytes, ZipArchiveMode mode)
    {
        try { return new ZipArchive(new MemoryStream(bytes), mode); }
        catch (InvalidDataException) { throw new AppException("Error_NotExcel"); }
    }

    /// <summary>The "All Data" sheet's XML part, through workbook.xml and its relationships.</summary>
    private static string FindAllDataPath(ZipArchive zip)
    {
        if (zip.GetEntry("xl/workbook.xml") is null) throw new AppException("Error_NotExcel");
        var sheet = LoadXml(zip, "xl/workbook.xml").Descendants(Ss + "sheet")
            .FirstOrDefault(s => ((string?)s.Attribute("name"))?.Trim() == AllDataSheet)
            ?? throw new AppException("Error_NoAllDataSheet");
        var rId = (string?)sheet.Attribute(DocRels + "id");
        var target = LoadXml(zip, "xl/_rels/workbook.xml.rels").Descendants(PkgRels + "Relationship")
            .FirstOrDefault(r => (string?)r.Attribute("Id") == rId)?.Attribute("Target")?.Value
            ?? throw new AppException("Error_ExcelBroken");
        return ResolvePath("xl", target);
    }

    /// <summary>Resolves a relationship Target (may contain "..") against the folder of the part that names it.</summary>
    private static string ResolvePath(string baseDir, string target)
    {
        if (target.StartsWith('/')) return target[1..];
        var parts = baseDir.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var seg in target.Split('/'))
        {
            if (seg is "" or ".") continue;
            if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else parts.Add(seg);
        }
        return string.Join('/', parts);
    }

    private static XDocument LoadXml(ZipArchive zip, string path)
    {
        using var s = (zip.GetEntry(path) ?? throw new AppException("Error_ExcelBroken")).Open();
        return XDocument.Load(s);
    }

    private static string ReadText(ZipArchive zip, string path)
    {
        using var reader = new StreamReader((zip.GetEntry(path) ?? throw new AppException("Error_ExcelBroken")).Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static void WriteText(ZipArchive zip, string path, string text)
    {
        zip.GetEntry(path)?.Delete();
        using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    private static string ReplaceFirst(string text, string find, string replacement)
    {
        var i = text.IndexOf(find, StringComparison.Ordinal);
        return i < 0 ? text : string.Concat(text.AsSpan(0, i), replacement, text.AsSpan(i + find.Length));
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string ColumnLetters(string? cellRef) =>
        new((cellRef ?? "").TakeWhile(char.IsAsciiLetterUpper).ToArray());

    private static int ColumnIndex(string? cellRef)
    {
        var letters = ColumnLetters(cellRef);
        if (letters.Length == 0) return -1;
        var n = 0;
        foreach (var ch in letters) n = n * 26 + (ch - 'A' + 1);
        return n - 1;
    }

    /// <summary>1 → A, 21 → U, 27 → AA.</summary>
    private static string ColumnName(int n)
    {
        var s = "";
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            s = (char)('A' + rem) + s;
            n = (n - 1) / 26;
        }
        return s;
    }

    [GeneratedRegex(@"(<dimension ref=""[A-Z]+\d+:[A-Z]+)\d+(""\s*/>)")] private static partial Regex DimensionRegex();
    [GeneratedRegex(@"<tableParts[\s\S]*?</tableParts>")] private static partial Regex TablePartsRegex();
    [GeneratedRegex(@"r:id=""([^""]+)""")] private static partial Regex RelIdRegex();
    [GeneratedRegex(@"<table[^>]*\sref=""([A-Z]+)1:([A-Z]+)(\d+)""")] private static partial Regex TableRefRegex();
    [GeneratedRegex(@"<tableColumn[^>]*\sname=""SN""[^>]*>\s*<calculatedColumnFormula[^>]*>([^<]+)</calculatedColumnFormula>")] private static partial Regex SnFormulaRegex();
    [GeneratedRegex(@"<calcPr[^>]*fullCalcOnLoad=")] private static partial Regex FullCalcRegex();
    [GeneratedRegex(@"<calcPr([^>]*)/>")] private static partial Regex CalcPrRegex();

    #endregion
}
