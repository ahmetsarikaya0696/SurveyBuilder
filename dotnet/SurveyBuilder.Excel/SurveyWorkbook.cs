using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using SurveyBuilder.Client;

namespace SurveyBuilder.Excel;

/// <summary>Location of a rejected template value. Row numbers are one-based.</summary>
public sealed record SurveyImportError(string Sheet, int Row, string Column, string Code, string Message);

/// <summary>Only valid previews contain a schema. The application must validate again on commit.</summary>
public sealed record SurveyImportPreview(string Title, JsonElement Schema, IReadOnlyList<SurveyImportError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Reads and writes versioned definition templates. No application or respondent identity is imported.</summary>
public static partial class SurveyWorkbook
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private const string TemplateVersion = "2";
    private static readonly Dictionary<string, string[]> Headers = new()
    {
        ["Meta"] = ["TemplateVersion", "Title"],
        ["Steps"] = ["StepKey", "Title"],
        ["Questions"] = ["QuestionKey", "Parent", "StepKey", "Type", "Label", "HideLabel", "Rows", "PlainEditor", "VisibleWhen", "VisibleValue", "Help"],
        ["Options"] = ["QuestionKey", "Value", "Label"],
        ["Rules"] = ["Target", "Required", "RequiredWhen", "RequiredValue", "MinLength", "MaxLength", "Min", "Max", "Regex", "CompareField", "CompareOp",
            "MinSelections", "MaxSelections", "ExclusiveValue"],
        ["Files"] = ["QuestionKey", "AllowedExtensions", "MaxSizeBytes"]
    };

    private sealed record Row(string Sheet, int Number, string[] Values)
    {
        public string this[string column] => Values[Array.IndexOf(Headers[Sheet], column)];
        public SurveyImportError Error(string column, string code, string message) => new(Sheet, Number, column, code, message);
    }

    private sealed class InvalidTemplate(SurveyImportError issue) : Exception
    {
        public SurveyImportError Issue => issue;
    }

    public static byte[] Export(string title, JsonElement schema, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) throw new ArgumentException("Başlık 1–200 karakter olmalı.");
        SurveyContract.ValidateSchema(schema, ct);
        var sheets = Headers.ToDictionary(h => h.Key, h => new List<string[]> { h.Value });
        sheets["Meta"].Add([TemplateVersion, title]);
        var membership = new Dictionary<string, string>();
        if (schema.TryGetProperty("steps", out var steps))
        {
            foreach (var step in steps.EnumerateArray())
            {
                var key = Value(step, "key");
                sheets["Steps"].Add([key, Value(step, "title")]);
                foreach (var field in step.GetProperty("fields").EnumerateArray()) membership.Add(field.GetString()!, key);
            }
        }
        Append(schema.GetProperty("components"), "");
        return WriteWorkbook(sheets, ct);

        static string Value(JsonElement node, string key)
        {
            if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(key, out var value)) return "";
            return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
        }

        void Append(JsonElement components, string parent)
        {
            foreach (var field in components.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                var key = Value(field, "key");
                var path = parent == "" ? key : $"{parent}.{key}";
                field.TryGetProperty("conditional", out var visible);
                sheets["Questions"].Add([key, parent, membership.GetValueOrDefault(path, ""), Value(field, "type"),
                    Value(field, "label"), Value(field, "hideLabel"), Value(field, "rows"),
                    field.TryGetProperty("editor", out _) ? "true" : "", Value(visible, "when"), Value(visible, "eq"), Value(field, "help")]);
                if (field.TryGetProperty("components", out var nested)) Append(nested, path);
                if (field.TryGetProperty("values", out var options))
                    foreach (var option in options.EnumerateArray())
                        sheets["Options"].Add([path, Value(option, "value"), Value(option, "label")]);
                if (!field.TryGetProperty("validate", out var rules)) continue;
                rules.TryGetProperty("requiredIf", out var condition);
                rules.TryGetProperty("compare", out var compare);
                sheets["Rules"].Add([path, Value(rules, "required"), Value(condition, "when"), Value(condition, "eq"),
                    Value(rules, "minLength"), Value(rules, "maxLength"), Value(rules, "min"), Value(rules, "max"),
                    Value(rules, "regex"), Value(compare, "field"), Value(compare, "op"),
                    Value(rules, "minSelections"), Value(rules, "maxSelections"), Value(rules, "exclusiveValue")]);
                if (rules.TryGetProperty("allowedExtensions", out var extensions) || rules.TryGetProperty("maxSizeBytes", out _))
                    sheets["Files"].Add([path, extensions.ValueKind == JsonValueKind.Array ?
                        string.Join(",", extensions.EnumerateArray().Select(e => e.GetString())) : "", Value(rules, "maxSizeBytes")]);
            }
        }
    }

    public static SurveyImportPreview Preview(Stream input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ct.ThrowIfCancellationRequested();
        try { return Map(ReadWorkbook(input, ct), ct); }
        catch (InvalidTemplate failure) { return new("", default, [failure.Issue]); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or ArgumentException or FormatException or OverflowException)
        {
            return new("", default, [new("Meta", 1, "", "INVALID_WORKBOOK", "Dosya okunamadı. Geçerli bir SurveyBuilder .xlsx şablonu kullanın.")]);
        }
    }

    private static SurveyImportPreview Map(Dictionary<string, List<Row>> sheets, CancellationToken ct)
    {
        var errors = new List<SurveyImportError>();
        var meta = sheets["Meta"].Single();
        var title = meta["Title"].Trim();
        if (title.Length is 0 or > 200) errors.Add(meta.Error("Title", "TITLE", "Başlık 1–200 karakter olmalı."));
        var fields = new Dictionary<string, (Row Row, JsonObject Field)>(StringComparer.Ordinal);
        var steps = new Dictionary<string, (Row Row, JsonArray Members)>(StringComparer.Ordinal);
        var components = new JsonArray();
        var root = new JsonObject { ["display"] = "form", ["components"] = components };
        var stepArray = new JsonArray();
        foreach (var row in sheets["Steps"])
        {
            var stepKey = row["StepKey"];
            var members = new JsonArray();
            if (stepKey.Length == 0 || !steps.TryAdd(stepKey, (row, members)))
                errors.Add(row.Error("StepKey", "STEP_KEY", "Boş veya tekrarlanan adım anahtarı."));
            stepArray.Add(new JsonObject { ["key"] = stepKey, ["title"] = row["Title"], ["fields"] = members });
        }
        if (steps.Count != 0) root["steps"] = stepArray;

        foreach (var row in sheets["Questions"])
        {
            ct.ThrowIfCancellationRequested();
            var parent = row["Parent"];
            var key = row["QuestionKey"];
            var path = parent.Length == 0 ? key : $"{parent}.{key}";
            var type = row["Type"];
            var field = new JsonObject { ["key"] = key, ["type"] = type, ["label"] = row["Label"], ["input"] = true };
            if (key.Length is 0 or > 100 || key.Contains('.') || parent.Count(c => c == '.') > 4 || !fields.TryAdd(path, (row, field)))
            {
                errors.Add(row.Error("QuestionKey", "QUESTION_KEY", "Soru anahtarı veya grup yolu geçersiz ya da yinelenmiş."));
                continue;
            }
            if (parent.Length == 0)
            {
                components.Add(field);
                var step = row["StepKey"];
                if (steps.TryGetValue(step, out var entry)) entry.Members.Add(key);
                else if (steps.Count != 0 || step.Length != 0) errors.Add(row.Error("StepKey", "REFERENCE", "Adım bulunamadı."));
            }
            else if (row["StepKey"] != "" || !fields.TryGetValue(parent, out var group) || group.Field["components"] is not JsonArray items)
                errors.Add(row.Error("Parent", "REFERENCE", "Üst grup daha önce tanımlanmalı. Alt sorularda StepKey boş olmalı."));
            else items.Add(field);
            if (type == "container") { field["tree"] = true; field["components"] = new JsonArray(); }
            if (type is "radio" or "selectboxes") field["values"] = new JsonArray();
            if (row["Help"] != "")
            {
                if (type == "container") errors.Add(row.Error("Help", "HELP", "Açıklamayı grup yerine soruya ekleyin."));
                else field["help"] = row["Help"];
            }
            Boolean(row, "HideLabel", field, "hideLabel");
            Integer(row, "Rows", field, "rows");
            if (row["PlainEditor"] != "")
            {
                if (row["PlainEditor"].Equals("true", StringComparison.OrdinalIgnoreCase)) field["editor"] = "";
                else errors.Add(row.Error("PlainEditor", "EDITOR", "Yalnızca true veya boş değer kullanılabilir."));
            }
            if (row["VisibleWhen"] != "" || row["VisibleValue"] != "")
                field["conditional"] = new JsonObject { ["show"] = true, ["when"] = row["VisibleWhen"], ["eq"] = row["VisibleValue"] };
        }

        var options = new HashSet<(string, string)>();
        foreach (var row in sheets["Options"])
        {
            ct.ThrowIfCancellationRequested();
            var key = row["QuestionKey"];
            if (!fields.TryGetValue(key, out var target) || target.Field["values"] is not JsonArray choices)
                errors.Add(row.Error("QuestionKey", "REFERENCE", "Seçenekli soru bulunamadı."));
            else if (!options.Add((key, row["Value"])))
                errors.Add(row.Error("Value", "DUPLICATE", "Seçenek değeri yinelenmiş."));
            else choices.Add(new JsonObject { ["value"] = row["Value"], ["label"] = row["Label"] });
        }
        var rulesByPath = new Dictionary<string, Row>();
        foreach (var row in sheets["Rules"])
        {
            ct.ThrowIfCancellationRequested();
            var key = row["Target"];
            if (!fields.TryGetValue(key, out var target) || !rulesByPath.TryAdd(key, row))
            {
                errors.Add(row.Error("Target", "REFERENCE", "Soru bulunamadı veya kurallar yinelenmiş."));
                continue;
            }
            var rules = new JsonObject();
            target.Field["validate"] = rules;
            Boolean(row, "Required", rules, "required");
            Integer(row, "MinLength", rules, "minLength");
            Integer(row, "MaxLength", rules, "maxLength");
            Integer(row, "MinSelections", rules, "minSelections");
            Integer(row, "MaxSelections", rules, "maxSelections");
            if (row["ExclusiveValue"] != "")
            {
                if (!options.Contains((key, row["ExclusiveValue"])))
                    errors.Add(row.Error("ExclusiveValue", "REFERENCE", "Bu sorunun Options sayfasındaki seçenek değerlerinden birini girin."));
                else rules["exclusiveValue"] = row["ExclusiveValue"];
            }
            if (row["Min"] != "") rules["min"] = row["Min"];
            if (row["Max"] != "") rules["max"] = row["Max"];
            if (row["Regex"] != "") rules["regex"] = row["Regex"];
            if (row["RequiredWhen"] != "" || row["RequiredValue"] != "")
                rules["requiredIf"] = new JsonObject { ["when"] = row["RequiredWhen"], ["eq"] = row["RequiredValue"] };
            if (row["CompareField"] != "" || row["CompareOp"] != "")
                rules["compare"] = new JsonObject { ["field"] = row["CompareField"], ["op"] = row["CompareOp"] };
        }
        var files = new Dictionary<string, Row>();
        foreach (var row in sheets["Files"])
        {
            var key = row["QuestionKey"];
            if (!fields.TryGetValue(key, out var target) || target.Row["Type"] != "file" || !files.TryAdd(key, row))
            {
                errors.Add(row.Error("QuestionKey", "REFERENCE", "Dosya sorusu bulunamadı veya ilke yinelenmiş."));
                continue;
            }
            var rules = (target.Field["validate"] ??= new JsonObject()).AsObject();
            if (row["AllowedExtensions"] != "")
            {
                var extensions = new JsonArray();
                foreach (var ext in row["AllowedExtensions"].Split(',', StringSplitOptions.TrimEntries)) extensions.Add(ext);
                rules["allowedExtensions"] = extensions;
            }
            Integer(row, "MaxSizeBytes", rules, "maxSizeBytes");
        }

        if (errors.Count != 0) return new(title, default, errors);
        using var document = JsonDocument.Parse(root.ToJsonString());
        try
        {
            SurveyContract.ValidateSchema(document.RootElement, ct);
            return new(title, document.RootElement.Clone(), []);
        }
        catch (ArgumentException e)
        {
            var location = e.Message.Split(':', 2)[0];
            var path = location.StartsWith("$.", StringComparison.Ordinal) ? location[2..] : location;
            if (path.EndsWith(".help", StringComparison.Ordinal) && fields.TryGetValue(path[..^5], out var question) && question.Row["Help"] != "")
                return new(title, default, [question.Row.Error("Help", "HELP", "Açıklamayı en fazla 2000 karakterlik düz metin olarak girin.")]);
            var error = path.StartsWith("steps.", StringComparison.Ordinal) && steps.TryGetValue(path[6..], out var step)
                ? step.Row.Error("StepKey", "STEP", "Adımın başlığını, sırasını ve sorularını kontrol edin.")
                : path == "steps" ? new SurveyImportError("Steps", 2, "StepKey", "STEP", "Adım sırası ve soru eşlemesi geçersiz.")
                : files.TryGetValue(path, out var file) ? file.Error("AllowedExtensions", "FILE", "Uzantı veya dosya boyutu geçersiz.")
                : rulesByPath.TryGetValue(path, out var rule) ? rule.Error("Target", "RULE", "Soru tipini, kuralları ve önceki sorulara yapılan başvuruları kontrol edin.")
                : fields.TryGetValue(path, out var field) ? field.Row.Error("QuestionKey", "FIELD", "Soru, tipi, seçenekleri veya koşulu geçersiz.")
                : new SurveyImportError("Questions", 2, "QuestionKey", "SCHEMA", "Anket tanımı geçersiz. Anahtarları, boyutu ve soru sayısını kontrol edin.");
            return new(title, default, [error]);
        }

        void Boolean(Row row, string column, JsonObject target, string key)
        {
            if (row[column] == "") return;
            if (bool.TryParse(row[column], out var value)) target[key] = value;
            else errors.Add(row.Error(column, "BOOLEAN", "true veya false bekleniyor."));
        }

        void Integer(Row row, string column, JsonObject target, string key)
        {
            if (row[column] == "") return;
            if (int.TryParse(row[column], NumberStyles.None, CultureInfo.InvariantCulture, out var value)) target[key] = value;
            else errors.Add(row.Error(column, "INTEGER", "Negatif olmayan bir tam sayı bekleniyor."));
        }
    }
}
