using System.Globalization;
using System.IO.Compression;
using System.Xml;
using ClosedXML.Excel;

namespace SurveyBuilder.Excel;

public static partial class SurveyWorkbook
{
    private const int MaxExpandedBytes = 10 * 1024 * 1024;
    private const int MaxRows = 12_000;
    private const int MaxCells = 50_000;

    private static byte[] WriteWorkbook(Dictionary<string, List<string[]>> sheets, CancellationToken ct)
    {
        using var workbook = new XLWorkbook();
        foreach (var (name, rows) in sheets)
        {
            var sheet = workbook.AddWorksheet(name);
            var columns = sheet.Columns(1, rows[0].Length);
            columns.Width = 22;
            columns.Style.NumberFormat.Format = "@";
            sheet.Column(rows[0].Length).Width = 35;
            sheet.SheetView.FreezeRows(1);
            var header = sheet.Range(1, 1, 1, rows[0].Length);
            header.Style.Font.Bold = true;
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#185660");
            for (var r = 0; r < rows.Count; r++)
            {
                ct.ThrowIfCancellationRequested();
                for (var c = 0; c < rows[r].Length; c++)
                {
                    var value = rows[r][c];
                    if (value == "") continue;
                    // Store literal strings, including labels starting with '='. Never create a formula.
                    sheet.Cell(r + 1, c + 1).Value = value.StartsWith('\'') ? "'" + value : value;
                }
            }
        }
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        ct.ThrowIfCancellationRequested();
        if (output.Length > MaxBytes) throw new ArgumentException("Çalışma kitabı 2 MiB sınırını aşıyor.");
        return output.ToArray();
    }

    private static Dictionary<string, List<Row>> ReadWorkbook(Stream input, CancellationToken ct)
    {
        using var source = new MemoryStream();
        var buffer = new byte[32768];
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            ct.ThrowIfCancellationRequested();
            if (source.Length + count > MaxBytes) Reject("LIMIT", "Dosya boyutu 2 MiB sınırını aşıyor.");
            source.Write(buffer, 0, count);
        }
        source.Position = 0;
        InspectArchive(source, ct);
        source.Position = 0;
        using var workbook = OpenWorkbook(source);
        if (workbook.Worksheets.Count != Headers.Count || workbook.Worksheets.Any(s => !Headers.ContainsKey(s.Name)))
            Reject("SHEETS", "Şablonun altı sayfasını ve sayfa adlarını koruyun.");
        // Shared strings repeat a full field path for every option in a nested group.
        var remaining = 8 * 1024 * 1024;
        var metadata = ReadSheet("Meta");
        if (metadata is not [var meta] || meta["TemplateVersion"] is not ("1" or TemplateVersion))
            throw new InvalidTemplate(new("Meta", 2, "TemplateVersion", "VERSION", "Şablon sürümü 1 veya 2 olmalı ve dosya tek anket içermeli."));
        var result = new Dictionary<string, List<Row>> { ["Meta"] = metadata };
        foreach (var name in Headers.Keys)
            if (name != "Meta") result.Add(name, ReadSheet(name, meta["TemplateVersion"] == "1"));
        return result;

        List<Row> ReadSheet(string name, bool legacy = false)
        {
            var header = Headers[name];
            // V2 only appends columns. Keep their values empty for V1 and reject unlabelled data there.
            var width = legacy ? name switch { "Questions" => 10, "Rules" => 11, _ => header.Length } : header.Length;
            var sheet = workbook.Worksheet(name);
            var rows = new List<Row>();
            var seenHeader = false;
            foreach (var sourceRow in sheet.RowsUsed(XLCellsUsedOptions.Contents))
            {
                ct.ThrowIfCancellationRequested();
                var rowNumber = sourceRow.RowNumber();
                var values = Enumerable.Repeat("", header.Length).ToArray();
                var row = new Row(name, rowNumber, values);
                foreach (var cell in sourceRow.CellsUsed(XLCellsUsedOptions.Contents))
                {
                    var index = cell.Address.ColumnNumber - 1;
                    if (index >= width)
                        throw new InvalidTemplate(row.Error(cell.Address.ColumnLetter, "COLUMN", "Şablon dışı sütun."));
                    if (cell.HasFormula)
                        throw new InvalidTemplate(row.Error(header[index], "FORMULA", "Formül yerine sabit değer girin."));
                    var value = cell.DataType switch
                    {
                        XLDataType.Text => cell.GetString(),
                        XLDataType.Boolean => cell.GetBoolean() ? "true" : "false",
                        XLDataType.Number => cell.GetDouble().ToString("R", CultureInfo.InvariantCulture),
                        XLDataType.DateTime when cell.GetDateTime().TimeOfDay == TimeSpan.Zero =>
                            cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        XLDataType.Blank => "",
                        _ => throw new InvalidTemplate(row.Error(header[index], "CELL", "Geçersiz hücre türü."))
                    };
                    if (value.Length > 2048 || (remaining -= value.Length) < 0) Reject("LIMIT", "Hücre metni sınırı aşıldı.");
                    values[index] = value;
                }
                if (rowNumber == 1)
                {
                    for (var i = 0; i < width; i++)
                        if (values[i] != header[i])
                            throw new InvalidTemplate(row.Error(header[i], "HEADER", "Sütun başlığı eksik veya yanlış sırada."));
                    seenHeader = true;
                }
                else if (values.Any(v => v != "")) rows.Add(row);
            }
            if (!seenHeader) throw new InvalidTemplate(new(name, 1, header[0], "HEADER", "Başlık satırı eksik."));
            return rows;
        }
    }

    private static XLWorkbook OpenWorkbook(Stream input)
    {
        try { return new XLWorkbook(input); }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            // OpenXML and ClosedXML report malformed parts using several different exception types.
            throw new InvalidDataException("Geçersiz çalışma kitabı.", e);
        }
    }

    private static void Reject(string code, string message) =>
        throw new InvalidTemplate(new("Meta", 1, "", code, message));

    // Bound the package before ClosedXML builds its object model. Reject active or linked content in any part.
    private static void InspectArchive(Stream input, CancellationToken ct)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count is < 1 or > 64) Reject("LIMIT", "Çalışma kitabının bölüm sayısı geçersiz.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = MaxExpandedBytes;
        var cells = 0;
        var rows = 0;
        var lastColumn = 'A' + Headers.Values.Max(columns => columns.Length) - 1;
        var elements = 0;
        var sheets = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        SurveyImportError? formula = null;
        var settings = new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = MaxExpandedBytes
        };
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = entry.FullName;
            if (!names.Add(name) || name.Contains("..", StringComparison.Ordinal) || name.Contains('\\') ||
                name.StartsWith('/') || name.Contains("externalLinks", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("vbaProject", StringComparison.OrdinalIgnoreCase) ||
                !(name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) ||
                  name.StartsWith("package/services/metadata/core-properties/", StringComparison.Ordinal) && name.EndsWith(".psmdcp", StringComparison.Ordinal)))
                Reject("PART", "Yalnızca makro ve ek içermeyen .xlsx dosyaları kabul edilir.");
            if (entry.Length > remaining) Reject("LIMIT", "Açılmış dosya boyutu 10 MiB sınırını aşıyor.");
            remaining -= (int)entry.Length;
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, settings);
            string address = "";
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if ((++elements & 255) == 0) ct.ThrowIfCancellationRequested();
                if (elements > 200_000 || reader.Depth > 48) Reject("LIMIT", "Çalışma kitabının yapısı çok büyük.");
                if (reader.LocalName == "Relationship")
                {
                    var target = reader.GetAttribute("Target") ?? "";
                    if (reader.GetAttribute("TargetMode")?.Equals("External", StringComparison.OrdinalIgnoreCase) == true ||
                        target.Contains(':') || target.Contains('\\') || target.StartsWith("//", StringComparison.Ordinal))
                        Reject("EXTERNAL", "Dış bağlantıları kaldırın.");
                    if (name == "xl/_rels/workbook.xml.rels" && reader.GetAttribute("Id") is { } id)
                        paths[target.StartsWith('/') ? target[1..] : "xl/" + target] = id;
                }
                if (name == "xl/workbook.xml" && reader.LocalName == "sheet" &&
                    reader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships") is { } sheetId)
                    sheets[sheetId] = reader.GetAttribute("name") ?? "";
                if (reader.LocalName is "externalReference" or "oleObject" or "connection" or "control" or "hyperlink")
                    Reject("EXTERNAL", "Dış bağlantıları ve gömülü nesneleri kaldırın.");
                if (reader.GetAttribute("ContentType")?.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) == true)
                    Reject("MACRO", "Makrolar desteklenmiyor.");
                if (reader.LocalName == "row" && (++rows > MaxRows ||
                    (reader.GetAttribute("r") is { } number && (!int.TryParse(number, out var n) || n is < 1 or > MaxRows))))
                    Reject("LIMIT", "Şablonda çok fazla satır var.");
                if (reader.LocalName == "c")
                {
                    address = reader.GetAttribute("r") ?? "";
                    if (++cells > MaxCells || address.Length is < 2 or > 6 || address[0] < 'A' || address[0] > lastColumn ||
                        !int.TryParse(address.AsSpan(1), out var line) || line is < 1 or > MaxRows)
                        Reject("LIMIT", "Hücre sayısı veya konumu şablon sınırlarının dışında.");
                }
                if (reader.LocalName is "f" or "formula" or "formula1" or "formula2" or "definedName")
                {
                    var column = new string(address.TakeWhile(char.IsAsciiLetter).ToArray());
                    int.TryParse(address.AsSpan(column.Length), out var row);
                    formula ??= new(name, Math.Max(row, 1), column, "FORMULA", "Formül yerine sabit değer girin.");
                }
            }
        }
        if (formula != null)
        {
            var sheet = paths.TryGetValue(formula.Sheet, out var id) && sheets.TryGetValue(id, out var label) ? label : "Meta";
            var column = formula.Column;
            if (Headers.TryGetValue(sheet, out var header) && column.Length == 1 && column[0] - 'A' < header.Length)
                column = header[column[0] - 'A'];
            throw new InvalidTemplate(formula with { Sheet = sheet, Column = column });
        }
        if (!names.Contains("[Content_Types].xml") || !names.Contains("xl/workbook.xml"))
            Reject("INVALID_WORKBOOK", "Şablon geçerli bir .xlsx dosyası olmalı.");
    }
}
