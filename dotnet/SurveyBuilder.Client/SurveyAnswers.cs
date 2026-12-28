using System.Text.Json;
using System.Text.Json.Nodes;

namespace SurveyBuilder.Client;

/// <summary>C# answer state shared by native Razor components; conditional answers are removed when hidden.</summary>
public sealed class SurveyAnswers
{
    private readonly JsonElement schema;
    private readonly JsonObject answers = new();
    /// <summary>Validates and retains an immutable copy of the published schema.</summary>
    public SurveyAnswers(JsonElement schema) { SurveyContract.ValidateSchema(schema); this.schema = schema.Clone(); }
    /// <summary>Constructs detached answer state from a completed response and its immutable version schema.</summary>
    public static SurveyAnswers FromSubmitted(JsonElement schema, JsonElement snapshot)
    {
        SurveyContract.ValidateAnswers(schema, snapshot);
        var result = new SurveyAnswers(schema);
        result.Load(snapshot);
        return result;
    }

    private void Load(JsonElement snapshot)
    {
        var restored = JsonNode.Parse(snapshot.GetRawText()) as JsonObject ?? throw new ArgumentException("Invalid answers.");
        answers.Clear();
        foreach (var pair in restored) answers[pair.Key] = pair.Value?.DeepClone();
        Prune();
    }

    /// <summary>Restore a server snapshot for this version and locate the saved visible question.</summary>
    public int Restore(SurveyProgress progress, int pageSize)
    {
        if (pageSize <= 0 || progress.ReceiptId != null || progress.Revision == null)
            throw new ArgumentException("Invalid draft.");
        Load(progress.Answers);
        var visible = VisibleKeys();
        var pages = SurveyContract.Pages(schema, visible, pageSize);
        return Math.Max(0, SurveyContract.ResumePage(pages, visible, progress.NextKey, schema.TryGetProperty("steps", out _)));
    }

    private string[] VisibleKeys() => schema.GetProperty("components").EnumerateArray().Where(Visible)
        .Select(f => f.GetProperty("key").GetString()!).ToArray();

    /// <summary>Visible steps from the immutable schema, or host-selected pages on legacy forms.</summary>
    public IReadOnlyList<SurveyPage> Pages(int pageSize) => SurveyContract.Pages(schema, VisibleKeys(), pageSize);

    /// <summary>Evaluates static and conditional required rules for a visible question.</summary>
    public bool Required(JsonElement field) =>
        field.TryGetProperty("validate", out var rules) &&
        ((rules.TryGetProperty("required", out var required) && required.GetBoolean()) ||
         (rules.TryGetProperty("requiredIf", out var condition) && Matches(condition)));

    /// <summary>Reads a text or radio value by its full container path.</summary>
    public string Text(string path) => At(path)?.GetValue<string>() ?? "";
    /// <summary>Reads a multi-choice selection.</summary>
    public bool Selected(string path, string choice) => At(path)?[choice]?.GetValue<bool>() == true;
    /// <summary>Updates text or radio state and clears newly hidden answers.</summary>
    public void SetText(string path, string value) { Set(path, JsonValue.Create(value)); Prune(); }
    /// <summary>Honors the upper limit, clears mutually exclusive choices and removes newly hidden answers.</summary>
    public void SetChoice(string path, string choice, bool selected)
    {
        if (At(path) is not JsonObject choices)
        {
            choices = new JsonObject();
            Set(path, choices);
        }
        if (selected && ChoiceRules(path) is { ValueKind: JsonValueKind.Object } rules)
        {
            var exclusive = rules.TryGetProperty("exclusiveValue", out var single) ? single.GetString() : null;
            if (choice == exclusive) choices.Clear();
            else
            {
                if (exclusive is not null) choices.Remove(exclusive);
                if (rules.TryGetProperty("maxSelections", out var max) &&
                    choices.Count(p => p.Value?.GetValue<bool>() == true) >= max.GetInt32()) return;
            }
        }
        choices[choice] = selected;
        Prune();
    }

    private JsonElement ChoiceRules(string path)
    {
        var field = schema;
        foreach (var key in path.Split('.'))
            field = field.GetProperty("components").EnumerateArray().First(f => f.GetProperty("key").GetString() == key);
        return field.TryGetProperty("validate", out var rules) ? rules : default;
    }

    /// <summary>Formats the choice instructions shared by the designer and the respondent form.</summary>
    public static string SelectionHint(int? minimum, int? maximum, string? exclusiveLabel)
    {
        var limits = (minimum, maximum) switch
        {
            (int min, int max) when min == max => $"Tam {min} seçenek işaretleyin.",
            (int min, int max) => $"En az {min}, en fazla {max} seçenek işaretleyin.",
            (int min, null) => $"En az {min} seçenek işaretleyin.",
            (null, int max) => $"En fazla {max} seçenek işaretleyin.",
            _ => ""
        };
        if (exclusiveLabel is null) return limits;
        return (limits.Length == 0 ? "" : limits + " ") + $"“{exclusiveLabel}” tek başına seçilir.";
    }
    /// <summary>Evaluates the restricted, server-validated equality condition.</summary>
    public bool Visible(JsonElement field) =>
        !field.TryGetProperty("conditional", out var condition) || Matches(condition);
    private bool Matches(JsonElement condition)
    {
        var value = At(condition.GetProperty("when").GetString()!);
        var expected = condition.GetProperty("eq").GetString()!;
        return value is JsonObject choices ? choices[expected]?.GetValue<bool>() == true : value?.GetValue<string>() == expected;
    }
    /// <summary>Serializes without reflection, including in trimmed WebAssembly.</summary>
    public JsonElement ToJson() { Prune(); using var doc = JsonDocument.Parse(answers.ToJsonString()); return doc.RootElement.Clone(); }
    /// <summary>Validates before transport; the API independently repeats validation.</summary>
    public void Validate() => SurveyContract.ValidateAnswers(schema, ToJson());
    private JsonNode? At(string path)
    {
        JsonNode? value = answers;
        foreach (var segment in path.Split('.')) { if (value is not JsonObject obj) return null; value = obj[segment]; }
        return value;
    }
    private void Set(string path, JsonNode? value)
    {
        var parts = path.Split('.'); var target = answers;
        foreach (var part in parts[..^1]) { if (target[part] is not JsonObject) target[part] = new JsonObject(); target = (JsonObject)target[part]!; }
        target[parts[^1]] = value;
    }
    private void Prune() => Visit(schema.GetProperty("components"), "");
    private void Visit(JsonElement fields, string prefix)
    {
        foreach (var field in fields.EnumerateArray())
        {
            var path = prefix + field.GetProperty("key").GetString();
            if (field.GetProperty("type").GetString() == "container") Visit(field.GetProperty("components"), path + ".");
            else if (!Visible(field)) Set(path, null);
        }
    }
}
