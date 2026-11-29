using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Skalda.Core.NotionCompat;

namespace Skalda.Core.Databases.Transfer;

internal static class DatabaseTransferExcel
{
    private const string SchemaSheetName = "_SkaldaSchema";

    public static void Write(
        string outputPath,
        string databaseTitle,
        IReadOnlyList<DbProperty> properties,
        IReadOnlyList<IReadOnlyList<Value>> rowValues,
        IReadOnlyList<IReadOnlyList<string>> formattedTexts)
    {
        using var wb = new XLWorkbook();
        var sheetName = SanitizeSheetName(string.IsNullOrWhiteSpace(databaseTitle) ? "Database" : databaseTitle);
        var ws = wb.Worksheets.Add(sheetName);

        var colWidths = new int[properties.Count];
        for (var c = 0; c < properties.Count; c++)
        {
            var header = properties[c].Name;
            var cell = ws.Cell(1, c + 1);
            cell.Value = header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F4F7");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            colWidths[c] = Math.Max(12, header.Length + 3);
        }
        ws.SheetView.FreezeRows(1);

        for (var r = 0; r < rowValues.Count; r++)
        {
            var excelRow = r + 2;
            var values = rowValues[r];
            var texts = formattedTexts[r];
            for (var c = 0; c < properties.Count; c++)
            {
                var p = properties[c];
                var v = values[c];
                var text = texts[c];
                var cell = ws.Cell(excelRow, c + 1);
                WriteTypedCell(cell, p, v, text);
                colWidths[c] = Math.Max(colWidths[c], Math.Min(55, (text?.Length ?? 0) + 2));
            }
        }

        if (properties.Count > 0)
            ws.Range(1, 1, Math.Max(1, rowValues.Count + 1), properties.Count).SetAutoFilter();

        for (var c = 0; c < properties.Count; c++)
            ws.Column(c + 1).Width = Math.Clamp(colWidths[c], 12, 55);

        // Store non-intrusive schema metadata on a hidden sheet so re-importing .xlsx retains exact types/configs.
        var schemaSheet = wb.Worksheets.Add(SchemaSheetName);
        schemaSheet.Visibility = XLWorksheetVisibility.VeryHidden;
        schemaSheet.Cell(1, 1).Value = "Index";
        schemaSheet.Cell(1, 2).Value = "Name";
        schemaSheet.Cell(1, 3).Value = "Type";
        schemaSheet.Cell(1, 4).Value = "Config";
        for (var c = 0; c < properties.Count; c++)
        {
            schemaSheet.Cell(c + 2, 1).Value = c;
            schemaSheet.Cell(c + 2, 2).Value = properties[c].Name;
            schemaSheet.Cell(c + 2, 3).Value = properties[c].Type;
            schemaSheet.Cell(c + 2, 4).Value = properties[c].ConfigJson;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var tmp = outputPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                wb.SaveAs(fs);
            File.Move(tmp, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    public static (string Title, List<string> Headers, List<List<string>> Rows, Dictionary<int, (string Type, string ConfigJson)> SchemaHints) Read(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var wb = new XLWorkbook(fs);

        var schemaHints = new Dictionary<int, (string Type, string ConfigJson)>();
        if (wb.Worksheets.TryGetWorksheet(SchemaSheetName, out var schemaSheet))
        {
            var usedSchema = schemaSheet.RangeUsed();
            if (usedSchema is not null)
            {
                foreach (var row in usedSchema.RowsUsed().Skip(1))
                {
                    if (row.Cell(1).TryGetValue<int>(out var idx))
                    {
                        var type = row.Cell(3).GetString();
                        var cfg = row.Cell(4).GetString();
                        if (!string.IsNullOrWhiteSpace(type))
                            schemaHints[idx] = (type, string.IsNullOrWhiteSpace(cfg) ? "{}" : cfg);
                    }
                }
            }
        }

        var sheet = wb.Worksheets.FirstOrDefault(s => s.Visibility == XLWorksheetVisibility.Visible && !string.Equals(s.Name, SchemaSheetName, StringComparison.OrdinalIgnoreCase))
            ?? wb.Worksheets.FirstOrDefault()
            ?? throw new InvalidDataException("The Excel workbook contains no worksheets.");

        var range = sheet.RangeUsed();
        if (range is null)
            return (sheet.Name, [], [], schemaHints);

        var firstRow = range.FirstRow();
        var colCount = range.ColumnCount();
        var headers = new List<string>(colCount);
        for (var c = 1; c <= colCount; c++)
        {
            var h = ReadCellText(firstRow.Cell(c)).Trim();
            headers.Add(h.Length == 0 ? $"Column {c}" : h);
        }

        var rows = new List<List<string>>();
        foreach (var row in range.RowsUsed().Skip(1))
        {
            var list = new List<string>(colCount);
            var anyNonEmpty = false;
            for (var c = 1; c <= colCount; c++)
            {
                var v = ReadCellText(row.Cell(c));
                if (!string.IsNullOrWhiteSpace(v)) anyNonEmpty = true;
                list.Add(v);
            }
            if (anyNonEmpty) rows.Add(list);
        }

        var title = string.Equals(sheet.Name, "Sheet1", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(path)
            : sheet.Name;
        return (title, headers, rows, schemaHints);
    }

    private static void WriteTypedCell(IXLCell cell, DbProperty p, Value v, string text)
    {
        switch (v)
        {
            case NullValue:
                cell.Value = Blank.Value;
                return;
            case BoolValue b when p.Type == PropertyTypes.Checkbox:
                cell.Value = b.Bool;
                return;
            case NumberValue n:
                cell.Value = n.Number;
                if (p.NumberFormat == "percent") cell.Style.NumberFormat.Format = "0.00%";
                else if (p.NumberFormat == "number_with_commas") cell.Style.NumberFormat.Format = "#,##0.##";
                return;
            case DateValue d when d.End is null:
                cell.Value = d.Start;
                cell.Style.DateFormat.Format = d.HasTime ? "yyyy-mm-dd hh:mm" : "yyyy-mm-dd";
                return;
            default:
                cell.Value = text ?? "";
                if (p.Type == PropertyTypes.Url && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                    cell.SetHyperlink(new XLHyperlink(uri));
                return;
        }
    }

    private static string ReadCellText(IXLCell cell)
    {
        if (cell.IsEmpty()) return "";
        return cell.DataType switch
        {
            XLDataType.Boolean => cell.GetBoolean() ? "Yes" : "No",
            XLDataType.Number => cell.GetDouble().ToString("0.############", CultureInfo.InvariantCulture),
            XLDataType.DateTime => ReadDateTime(cell.GetDateTime()),
            XLDataType.TimeSpan => cell.GetTimeSpan().ToString(),
            _ => cell.GetFormattedString(),
        };

        static string ReadDateTime(DateTime dt) =>
            dt.TimeOfDay == TimeSpan.Zero
                ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : dt.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
    }

    private static string SanitizeSheetName(string name)
    {
        var invalid = new[] { '\\', '/', '?', '*', '[', ']', ':' };
        var cleaned = new string(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "Database";
        if (cleaned.Length > 31) cleaned = cleaned[..31].TrimEnd();
        return cleaned.Length == 0 ? "Database" : cleaned;
    }
}
