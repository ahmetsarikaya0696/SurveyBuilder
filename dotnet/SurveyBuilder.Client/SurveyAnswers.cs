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
    /// <summary>Restore a server snapshot for this version and locate the saved visible question.</summary>
    public int Restore(SurveyProgress progress, int pageSize)
    {
        if (pageSize <= 0 || progress.ReceiptId != null || progress.Revision == null)
            throw new ArgumentException("Invalid draft.");
        var restored = JsonNode.Parse(progress.Answers.GetRawText()) as JsonObject ?? throw new ArgumentException("Invalid answers.");
        answers.Clear();
        foreach (var pair in restored) answers[pair.Key] = pair.Value?.DeepClone();
        Prune();
        var visible = schema.GetProperty("components").EnumerateArray().Where(Visible)
            .Select(f => f.GetProperty("key").GetString()).ToList();
        var index = visible.IndexOf(progress.NextKey);
        return Math.Max(index, 0) / pageSize;
    }

    /// <summary>Reads a text or radio value by its full container path.</summary>
    public string Text(string path) => At(path)?.GetValue<string>() ?? "";
    /// <summary>Reads a multi-choice selection.</summary>
    public bool Selected(string path, string choice) => At(path)?[choice]?.GetValue<bool>() == true;
    /// <summary>Updates text or radio state and clears newly hidden answers.</summary>
    public void SetText(string path, string value) { Set(path, JsonValue.Create(value)); Prune(); }
    /// <summary>Updates a checkbox and clears newly hidden answers.</summary>
    public void SetChoice(string path, string choice, bool selected)
    {
        if (At(path) is not JsonObject) Set(path, new JsonObject());
        ((JsonObject)At(path)!)[choice] = selected;
        Prune();
    }
    /// <summary>Evaluates the restricted, server-validated equality condition.</summary>
    public bool Visible(JsonElement field)
    {
        if (!field.TryGetProperty("conditional", out var condition)) return true;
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
