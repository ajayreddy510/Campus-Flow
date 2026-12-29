using System.Text;
using ClosedXML.Excel;

namespace CampusFlow.Api.Core;

/// <summary>Reads the first sheet of a .csv or .xlsx upload into rows keyed by normalised header.</summary>
public static class TabularFile
{
    public const int MaxRows = 5000;
    public const int MaxBytes = 5 * 1024 * 1024;

    public record Row(int Number, Dictionary<string, string> Cells)
    {
        /// <summary>Returns the first non-empty value among several accepted header names.</summary>
        public string Get(params string[] headers)
        {
            foreach (var h in headers)
                if (Cells.TryGetValue(Normalise(h), out var v) && v.Length > 0) return v;
            return "";
        }
    }

    public static string Normalise(string header) =>
        new(header.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static async Task<List<Row>> ReadAsync(IFormFile? file)
    {
        if (file == null || file.Length == 0) throw ApiException.BadRequest("Choose a file to upload.");
        if (file.Length > MaxBytes) throw ApiException.BadRequest("The file is larger than 5 MB.");
        await using var stream = file.OpenReadStream();
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        List<string[]> raw;
        switch (ext)
        {
            case ".csv":
                using (var reader = new StreamReader(stream, Encoding.UTF8)) raw = ParseCsv(await reader.ReadToEndAsync());
                break;
            case ".xlsx":
                raw = ParseXlsx(stream);
                break;
            default:
                throw ApiException.BadRequest("Upload a .csv or .xlsx file.");
        }

        var headerIndex = raw.FindIndex(r => r.Any(c => c.Length > 0));
        if (headerIndex < 0) throw ApiException.BadRequest("The file is empty.");
        var headers = raw[headerIndex].Select(Normalise).ToArray();
        var rows = new List<Row>();
        for (var i = headerIndex + 1; i < raw.Count; i++)
        {
            if (raw[i].All(c => c.Length == 0)) continue;
            var cells = new Dictionary<string, string>();
            for (var c = 0; c < headers.Length && c < raw[i].Length; c++)
                if (headers[c].Length > 0) cells.TryAdd(headers[c], raw[i][c]);
            rows.Add(new Row(i + 1, cells));
        }
        if (rows.Count == 0) throw ApiException.BadRequest("The file has a header row but no data.");
        if (rows.Count > MaxRows) throw ApiException.BadRequest($"Import at most {MaxRows} rows at a time.");
        return rows;
    }

    private static List<string[]> ParseXlsx(Stream stream)
    {
        try
        {
            using var book = new XLWorkbook(stream);
            var range = book.Worksheets.First().RangeUsed();
            if (range == null) return [];
            if (range.RowCount() > MaxRows + 1) throw ApiException.BadRequest($"Import at most {MaxRows} rows at a time.");
            return range.Rows().Select(r => r.Cells().Select(c => c.GetFormattedString().Trim()).ToArray()).ToList();
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            throw ApiException.BadRequest("That .xlsx file could not be read. Try saving it again or upload a .csv.");
        }
    }

    public static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        void EndCell() { row.Add(cell.ToString().Trim()); cell.Clear(); }
        void EndRow() { EndCell(); rows.Add([.. row]); row.Clear(); }
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') EndCell();
            else if (ch == '\n') EndRow();
            else if (ch != '\r') cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    public record Sheet(string Name, string[] Headers, IEnumerable<object?[]> Rows);

    public static byte[] ToXlsx(string sheet, string[] headers, IEnumerable<object?[]> rows) => ToXlsx(new Sheet(sheet, headers, rows));

    public static byte[] ToXlsx(params Sheet[] sheets)
    {
        using var book = new XLWorkbook();
        foreach (var s in sheets) Fill(book.AddWorksheet(s.Name), s.Headers, s.Rows);
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Fill(IXLWorksheet ws, string[] headers, IEnumerable<object?[]> rows)
    {
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).SetValue(headers[c]).Style.Font.SetBold();
        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++) ws.Cell(r, c + 1).SetValue(XLCellValue.FromObject(row[c]));
            r++;
        }
        ws.SheetView.FreezeRows(1);
        for (var c = 1; c <= headers.Length; c++) ws.Column(c).Width = 20;
    }
}
