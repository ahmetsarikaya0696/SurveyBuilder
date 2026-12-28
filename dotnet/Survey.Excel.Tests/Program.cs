using System.IO.Compression;
using System.Text.Json;
using ClosedXML.Excel;
using SurveyBuilder.Excel;

var schema = Json("""
    {"display":"form","steps":[{"key":"identity","title":"Bilgiler","fields":["group","start"]},
      {"key":"evidence","title":"Belgeler","fields":["end","proof","notes","count"]}],
     "components":[
        {"key":"group","label":"=SUM(A1:A2)","input":true,"type":"container","tree":true,"components":[
          {"key":"choice","label":"Belge var mı?","input":true,"type":"radio","validate":{"required":true},
           "values":[{"value":"yes","label":"Evet"},{"value":"no","label":"Hayır"}]}]},
        {"key":"start","label":"Başlangıç","type":"date","input":true,"validate":{"min":"2025-01-01"}},
        {"key":"end","label":"Bitiş","type":"date","input":true,"validate":{"max":"2026-12-31","compare":{"field":"start","op":"gte"}}},
        {"key":"proof","label":"Dayanak","type":"file","input":true,
         "conditional":{"when":"group.choice","eq":"yes","show":true},
         "validate":{"requiredIf":{"when":"group.choice","eq":"yes"},"maxSizeBytes":4096,"allowedExtensions":[".pdf",".png"]}},
        {"key":"notes","label":"'Açıklama","type":"textarea","input":true,"hideLabel":false,"editor":"","rows":5,
         "validate":{"required":false,"minLength":2,"maxLength":20,"regex":"^[A-Z]+$"}},
        {"key":"count","label":"Miktar","type":"number","input":true,"validate":{"min":"1.5","max":"100"}}
     ]}
    """);
const string title = "Örnek anket";
var data = SurveyWorkbook.Export(title, schema);
var passed = 0;
Test("round-trip preserves groups, steps, file limits, conditions, comparisons, dates and literal labels", () =>
{
    using var stream = new MemoryStream(data);
    var result = SurveyWorkbook.Preview(stream);
    if (!result.IsValid) throw new Exception(string.Join(", ", result.Errors));
    if (!stream.CanRead || result.Title != title || !JsonElement.DeepEquals(schema, result.Schema))
        throw new Exception($"Farklı tanım: {result.Schema}");
});
Test("legacy flat schema round-trips without synthesizing steps or validation", () =>
{
    var legacy = Json("""
        {"display":"form","components":[{"type":"textfield","key":"answer","label":"İl","input":true}]}
        """);
    using var stream = new MemoryStream(SurveyWorkbook.Export(title, legacy));
    if (!JsonElement.DeepEquals(legacy, SurveyWorkbook.Preview(stream).Schema)) throw new Exception();
});
Test("empty template is editable", () =>
{
    var empty = Json("""{"display":"form","components":[]}""");
    using var stream = new MemoryStream(SurveyWorkbook.Export(title, empty));
    if (!SurveyWorkbook.Preview(stream).IsValid) throw new Exception();
});
Test("unsupported template version", () => Reject(Edit("Meta", "A2", "2"), "VERSION", "Meta", 2));
Test("duplicate question key", () => Reject(Edit("Questions", "A5", "start"), "QUESTION_KEY", "Questions", 5));
Test("unknown step", () => Reject(Edit("Questions", "C2", "unknown"), "REFERENCE", "Questions", 2));
Test("duplicate option", () => Reject(Edit("Options", "B3", "yes"), "DUPLICATE", "Options", 3));
Test("unknown target rejected", () => Reject(Edit("Rules", "A2", "other"), "REFERENCE", "Rules", 2));
Test("cross-step cycle rejected by shared contract", () => Reject(Change(w =>
{
    var rules = w.Worksheet("Rules");
    rules.Cell("J3").Value = "end";
    rules.Cell("K3").Value = "gte";
}), "RULE", "Rules", 3));
Test("unsupported file extension", () => Reject(Edit("Files", "B2", ".txt"), "FILE", "Files", 2));
Test("header changes rejected", () => Reject(Edit("Questions", "A1", "Key"), "HEADER", "Questions", 1));
Test("formulas rejected before evaluation with sheet and row", () =>
    Reject(Change(w => w.Worksheet("Questions").Cell("B3").FormulaA1 = "1+1"), "FORMULA", "Questions", 3));
Test("corrupt upload reports a workbook error", () => Reject([0, 1, 2], "INVALID_WORKBOOK"));
Test("compressed byte limit", () => Reject(new byte[SurveyWorkbook.MaxBytes + 1], "LIMIT"));
Test("external relationships rejected", () =>
    Reject(WithPart("xl/_rels/extra.xml.rels", "<Relationships><Relationship TargetMode='External' Target='https://example.invalid'/></Relationships>"), "EXTERNAL"));
Test("macro part rejected", () => Reject(WithPart("xl/vbaProject.bin", "ignored"), "PART"));
Test("uncompressed byte limit", () => Reject(WithPart("xl/large.xml", new string('a', 10 * 1024 * 1024)), "LIMIT"));
Test("cancellation propagates", () =>
{
    using var stream = new MemoryStream(data);
    try { SurveyWorkbook.Preview(stream, new CancellationToken(true)); }
    catch (OperationCanceledException) { return; }
    throw new Exception();
});
Console.WriteLine($"Passed {passed} workbook tests.");

void Test(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine($"PASS {name}");
}

static void Reject(byte[] workbook, string code, string? sheet = null, int? row = null)
{
    using var stream = new MemoryStream(workbook);
    var result = SurveyWorkbook.Preview(stream);
    if (result.IsValid || result.Schema.ValueKind != JsonValueKind.Undefined ||
        !result.Errors.Any(e => e.Code == code && (sheet is null || e.Sheet == sheet) && (row == null || e.Row == row)))
        throw new Exception($"Beklenen {code}, dönen: {string.Join(", ", result.Errors)}");
}

byte[] WithPart(string name, string dataToAdd)
{
    using var copy = new MemoryStream();
    copy.Write(data);
    using (var zip = new ZipArchive(copy, ZipArchiveMode.Update, leaveOpen: true))
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(dataToAdd);
    }
    return copy.ToArray();
}

byte[] Edit(string sheet, string address, string value) => Change(w => w.Worksheet(sheet).Cell(address).Value = value);

byte[] Change(Action<XLWorkbook> apply)
{
    using var original = new MemoryStream(data);
    using var workbook = new XLWorkbook(original);
    apply(workbook);
    using var changed = new MemoryStream();
    workbook.SaveAs(changed);
    return changed.ToArray();
}

static JsonElement Json(string source)
{
    using var document = JsonDocument.Parse(source);
    return document.RootElement.Clone();
}
