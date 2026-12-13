using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace FollowUpApi.Features.DataTransfer;

/// <summary>Bounded, data-only importer. Never evaluates formulas or follows external links.</summary>
public static class TabularFiles
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxRows = 1000;
    public const int MaxColumns = 30;
    public static List<string[]> Read(byte[] bytes, string name)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("Choose a CSV or XLSX file up to 5 MB.");
        var rows = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".csv" => Csv(bytes), ".xlsx" => Xlsx(bytes),
            _ => throw new InvalidDataException("Only UTF-8 CSV and data-only XLSX are supported.")
        };
        if (rows.Count < 2) throw new InvalidDataException("Include a header row and at least one data row.");
        var headers = rows[0];
        if (headers.Any(string.IsNullOrWhiteSpace) || headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
            throw new InvalidDataException("Column headings must be non-empty and unique.");
        if (rows.Any(r => r.Length > headers.Length)) throw new InvalidDataException("A data row has more cells than the header.");
        return rows.Select(r => r.Concat(Enumerable.Repeat("", headers.Length - r.Length)).ToArray()).ToList();
    }
    private static void Add(List<string[]> rows, string[] row)
    {
        if (row.Length > MaxColumns || row.Any(v => v.Length > 2000 || v.Contains('\0')))
            throw new InvalidDataException("Maximum 30 columns and 2,000 characters per cell; null characters are not allowed.");
        if (row.All(string.IsNullOrWhiteSpace)) return;
        rows.Add(row);
        if (rows.Count > MaxRows + 1) throw new InvalidDataException("Maximum 1,000 data rows per import.");
    }
    private static List<string[]> Csv(byte[] bytes)
    {
        using var reader = new StringReader(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
        using var parser = new TextFieldParser(reader) { TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        var rows = new List<string[]>();
        while (!parser.EndOfData) Add(rows, parser.ReadFields() ?? []);
        return rows;
    }
    private static List<string[]> Xlsx(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        if (zip.Entries.Count > 200 || zip.Entries.Sum(e => e.Length) > 20 * 1024 * 1024)
            throw new InvalidDataException("Workbook expands beyond the 20 MB safety limit.");
        if (zip.Entries.Any(e => e.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase) || e.FullName.Contains("externalLinks", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Remove macros and external links before import.");
        XDocument Xml(string path)
        {
            var entry = zip.GetEntry(path) ?? throw new InvalidDataException("Invalid XLSX structure.");
            using var stream = entry.Open();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20 * 1024 * 1024 });
            return XDocument.Load(xml);
        }
        var workbook = Xml("xl/workbook.xml");
        var sheets = workbook.Descendants().Where(e => e.Name.LocalName == "sheet").ToArray();
        if (sheets.Length != 1) throw new InvalidDataException("Use a workbook with exactly one worksheet. Save the required sheet as CSV if needed.");
        var relation = sheets[0].Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
        var rel = Xml("xl/_rels/workbook.xml.rels").Descendants().FirstOrDefault(e => (string?)e.Attribute("Id") == relation);
        var target = (string?)rel?.Attribute("Target") ?? "";
        if (target.Contains("..") || (string?)rel?.Attribute("TargetMode") == "External") throw new InvalidDataException("Unsupported worksheet relationship.");
        var path = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
        var strings = zip.GetEntry("xl/sharedStrings.xml") == null ? [] : Xml("xl/sharedStrings.xml").Descendants().Where(e => e.Name.LocalName == "si")
            .Select(e => string.Concat(e.Descendants().Where(t => t.Name.LocalName == "t").Select(t => t.Value))).ToArray();
        var rows = new List<string[]>();
        foreach (var row in Xml(path).Descendants().Where(e => e.Name.LocalName == "row"))
        {
            var cells = new SortedDictionary<int, string>();
            foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                if (cell.Elements().Any(e => e.Name.LocalName == "f")) throw new InvalidDataException("Formulas are not imported. Paste values into a copy of the workbook first.");
                var reference = (string?)cell.Attribute("r") ?? "";
                var col = 0;
                foreach (var c in reference.TakeWhile(char.IsLetter)) { col = checked(col * 26 + char.ToUpperInvariant(c) - 'A' + 1); if (col > MaxColumns) break; }
                if (col < 1 || col > MaxColumns || cells.ContainsKey(col)) throw new InvalidDataException("Invalid cell reference or more than 30 columns.");
                var type = (string?)cell.Attribute("t");
                var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
                if (type == "s") value = int.TryParse(value, out var n) && n >= 0 && n < strings.Length ? strings[n] : throw new InvalidDataException("Invalid shared string.");
                else if (type == "inlineStr") value = string.Concat(cell.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
                else if (type is "e" or "b") throw new InvalidDataException("Error and boolean cells are not supported in import data.");
                cells[col] = value;
            }
            if (cells.Count > 0) Add(rows, Enumerable.Range(1, cells.Keys.Max()).Select(i => cells.GetValueOrDefault(i, "")).ToArray());
        }
        return rows;
    }
    public static string Cell(string? value)
    {
        value ??= "";
        // Quote for CSV syntax and neutralize spreadsheet formulas, including whitespace prefixes.
        var start = value.TrimStart();
        if ((start.Length > 0 && "=+-@＝＋－＠".Contains(start[0])) || value.Any(char.IsControl))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    public static byte[] Write(IEnumerable<string[]> rows) => Encoding.UTF8.GetPreamble()
        .Concat(Encoding.UTF8.GetBytes(string.Join("\r\n", rows.Select(r => string.Join(",", r.Select(Cell)))))).ToArray();
}
