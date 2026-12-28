using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

#if SURVEY_CLIENT
namespace SurveyBuilder.Client;
#else
namespace Survey.Core;
#endif

/// <summary>
/// Validates versioned components, named steps and declarative validation rules.
/// Unsupported Form.io settings fail closed, including scripts, HTML and remote data. Conditions use a restricted choice-equality contract.
/// Raw builder output must be mapped to this contract before publication; do not strip unknown rules silently.
/// </summary>
public static partial class SurveyContract
{
    private const int MaxBytes = 262144;
    private const int MaxComponents = 200;

    /// <summary>Rejects unsupported or ambiguous schemas before they can be published.</summary>
    public static void ValidateSchema(JsonElement schema) => ValidateSchema(schema, default);

    /// <summary>Checks a candidate version, observing cancellation between components.</summary>
    public static void ValidateSchema(JsonElement schema, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckSize(schema);
        Object(schema, "$", "display", "components", "steps");
        if (Text(schema, "display", "$") != "form") Fail("$.display", "Only form display is supported.");
        var count = 0;
        Components(Required(schema, "components", "$"), "$", 0, ref count, cancellationToken);
        Conditions(schema.GetProperty("components"), "", new Dictionary<string, JsonElement>());
        ValidateSteps(schema);
    }

    /// <summary>
    /// Validates answers against a trusted stored version, never a schema supplied with the response.
    /// Unknown fields, choice values and incorrect JSON types are rejected.
    /// </summary>
    public static void ValidateAnswers(JsonElement publishedSchema, JsonElement answers) =>
        ValidateAnswers(publishedSchema, answers, default);

    /// <summary>Validates a full submission, observing cancellation between questions.</summary>
    public static void ValidateAnswers(JsonElement publishedSchema, JsonElement answers, CancellationToken cancellationToken)
    {
        ValidateSchema(publishedSchema, cancellationToken);
        CheckSize(answers);
        Answers(publishedSchema.GetProperty("components"), answers, "$answers", answers, cancellationToken: cancellationToken);
    }

    private static void Components(JsonElement components, string path, int depth, ref int count, CancellationToken cancellationToken)
    {
        if (depth > 5) Fail(path, "Container nesting exceeds five levels.");
        if (components.ValueKind != JsonValueKind.Array) Fail(path, "Components must be an array.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in components.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++count > MaxComponents) Fail(path, "Too many components.");
            Object(component, path, "type", "key", "label", "help", "input", "validate", "components",
                "tree", "hideLabel", "values", "rows", "editor", "conditional");
            var key = Text(component, "key", path);
            Identifier(key, path);
            if (!keys.Add(key)) Fail(path, "Duplicate component key.");
            var childPath = $"{path}.{key}";
            var type = Text(component, "type", childPath);
            if (type is not ("container" or "textfield" or "textarea" or "radio" or "selectboxes" or "number" or "date" or "file"))
                Fail(childPath, "Unsupported component type.");
            if (type == "file" && depth != 0) Fail(childPath, "File fields must be top-level components.");
            PlainText(Text(component, "label", childPath), childPath);
            if (Required(component, "input", childPath).ValueKind != JsonValueKind.True)
                Fail(childPath, "Input must be true.");
            OptionalBoolean(component, "hideLabel", childPath);
            if (type == "container")
            {
                Forbid(component, childPath, "validate", "values", "rows", "editor", "conditional", "help");
                if (Required(component, "tree", childPath).ValueKind != JsonValueKind.True)
                    Fail(childPath, "Container tree must be true.");
                Components(Required(component, "components", childPath), childPath, depth + 1, ref count, cancellationToken);
                continue;
            }
            Forbid(component, childPath, "components", "tree");
            if (component.TryGetProperty("help", out _))
                PlainText(Text(component, "help", childPath + ".help"), childPath + ".help");
            if (component.TryGetProperty("validate", out var validation))
            {
                ValidateRules(type, validation, childPath);
            }
            if (type is "radio" or "selectboxes")
            {
                Forbid(component, childPath, "rows", "editor");
                var values = Required(component, "values", childPath);
                if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() is < 2 or > 100)
                    Fail(childPath, "Provide between two and 100 choices.");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var choice in values.EnumerateArray())
                {
                    Object(choice, childPath, "label", "value");
                    var value = Text(choice, "value", childPath);
                    Identifier(value, childPath);
                    if (!seen.Add(value)) Fail(childPath, "Duplicate choice value.");
                    PlainText(Text(choice, "label", childPath), childPath);
                }
                if (type == "selectboxes" && validation.ValueKind == JsonValueKind.Object)
                    ValidateSelectionRules(validation, seen, childPath);
            }
            else
            {
                Forbid(component, childPath, "values");
                if (type != "textarea") Forbid(component, childPath, "rows", "editor");
                if (component.TryGetProperty("editor", out var editor) &&
                    (editor.ValueKind != JsonValueKind.String || editor.GetString() != ""))
                    Fail(childPath, "Rich text editors are unsupported.");
                if (component.TryGetProperty("rows", out var rows) &&
                    (rows.ValueKind != JsonValueKind.Number || !rows.TryGetInt32(out var number) || number is < 1 or > 20))
                    Fail(childPath, "Rows must be between one and 20.");
            }
        }
    }

    private static void Answers(JsonElement components, JsonElement answers, string path, JsonElement rootAnswers, HashSet<string>? through = null, bool enforce = true, CancellationToken cancellationToken = default)
    {
        var fields = components.EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!);
        Object(answers, path, fields.Keys.ToArray());
        foreach (var (key, field) in fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var childPath = $"{path}.{key}";
            var type = field.GetProperty("type").GetString();
            answers.TryGetProperty(key, out var value);
            var missing = value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
            var validateRequired = enforce && (through is null || through.Contains(key));
            if (type == "container")
            {
                // Missing containers must still enforce required children.
                Answers(field.GetProperty("components"), missing ? EmptyObject : value, childPath, rootAnswers, null, validateRequired, cancellationToken);
                continue;
            }
            if (!Visible(field, rootAnswers))
            {
                if (!EmptyHidden(field, value, childPath)) Fail(childPath, "Hidden fields cannot contain an answer.");
                continue;
            }
            field.TryGetProperty("validate", out var validation);
            var required = validateRequired && IsRequired(field, rootAnswers);
            if (missing) { if (required) Fail(childPath, "Answer is required."); continue; }
            if (type == "selectboxes")
            {
                var choices = field.GetProperty("values").EnumerateArray().Select(c => c.GetProperty("value").GetString()!).ToArray();
                Object(value, childPath, choices);
                var selected = 0;
                foreach (var choice in value.EnumerateObject())
                {
                    if (choice.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        Fail(childPath, "Choice selections must be booleans.");
                    if (choice.Value.GetBoolean()) selected++;
                }
                if (required && selected == 0) Fail(childPath, "Select at least one choice.");
                if (selected > 0 && validation.ValueKind == JsonValueKind.Object)
                    ValidateSelection(validation, value, selected, childPath, validateRequired);
                continue;
            }
            if (value.ValueKind != JsonValueKind.String) Fail(childPath, "Answer must be a string.");
            var text = value.GetString()!;
            if (required && string.IsNullOrWhiteSpace(text)) Fail(childPath, "Answer is required.");
            if (type == "radio")
            {
                if (text.Length != 0 && !field.GetProperty("values").EnumerateArray().Any(c => c.GetProperty("value").GetString() == text))
                    Fail(childPath, "Unknown choice value.");
            }
            else
            {
                var min = Length(validation, "minLength", 0, childPath);
                var max = Length(validation, "maxLength", 10000, childPath);
                if (text.Length > max || (text.Length > 0 && text.Length < min))
                    Fail(childPath, "Answer length is outside allowed bounds.");
                if (text.Length > 0) ValidateValue(type!, validation, text, childPath, rootAnswers, validateRequired);
            }
        }
    }

    private static void Conditions(JsonElement components, string prefix, Dictionary<string, JsonElement> sources)
    {
        foreach (var field in components.EnumerateArray())
        {
            var key = prefix + field.GetProperty("key").GetString();
            var type = field.GetProperty("type").GetString();
            if (type == "container") { Conditions(field.GetProperty("components"), key + ".", sources); continue; }
            if (field.TryGetProperty("conditional", out var condition))
            {
                Object(condition, key, "show", "when", "eq");
                if (Required(condition, "show", key).ValueKind != JsonValueKind.True) Fail(key, "Condition show must be true.");
                CheckChoiceSource(condition, key, sources);
            }
            if (field.TryGetProperty("validate", out var validation))
            {
                if (validation.TryGetProperty("requiredIf", out var requiredIf))
                    CheckChoiceSource(requiredIf, key, sources);
                if (validation.TryGetProperty("compare", out var compare))
                {
                    var source = Text(compare, "field", key);
                    if (!sources.TryGetValue(source, out var earlier) || earlier.GetProperty("type").GetString() != type)
                        Fail(key, "Compare requires a preceding field of the same type.");
                }
            }
            // Only preceding fields may be referenced, so cycles (also across rule types) cannot be published.
            sources.Add(key, field);
        }
    }

    private static void CheckChoiceSource(JsonElement condition, string key, Dictionary<string, JsonElement> sources)
    {
        var source = Text(condition, "when", key);
        var choice = Text(condition, "eq", key);
        if (!sources.TryGetValue(source, out var earlier) || earlier.TryGetProperty("conditional", out _) ||
            !earlier.TryGetProperty("values", out var values) ||
            !values.EnumerateArray().Any(v => v.GetProperty("value").GetString() == choice))
            Fail(key, "Condition must reference a preceding unconditional choice and one of its values.");
    }

    private static bool Visible(JsonElement field, JsonElement rootAnswers) =>
        !field.TryGetProperty("conditional", out var condition) || Matches(condition, rootAnswers);

    internal static bool IsRequired(JsonElement field, JsonElement rootAnswers) =>
        field.TryGetProperty("validate", out var rules) &&
        ((rules.TryGetProperty("required", out var required) && required.GetBoolean()) ||
         (rules.TryGetProperty("requiredIf", out var condition) && Matches(condition, rootAnswers)));

    private static JsonElement ValueAt(JsonElement rootAnswers, string path)
    {
        var selected = rootAnswers;
        foreach (var part in path.Split('.'))
            if (selected.ValueKind != JsonValueKind.Object || !selected.TryGetProperty(part, out selected)) return default;
        return selected;
    }

    private static bool Matches(JsonElement condition, JsonElement rootAnswers)
    {
        var selected = ValueAt(rootAnswers, condition.GetProperty("when").GetString()!);
        var expected = condition.GetProperty("eq").GetString()!;
        return selected.ValueKind == JsonValueKind.String ? selected.GetString() == expected :
            selected.ValueKind == JsonValueKind.Object && selected.TryGetProperty(expected, out var value) && value.ValueKind == JsonValueKind.True;
    }

    private static bool EmptyHidden(JsonElement field, JsonElement value, string path)
    {
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return true;
        if (field.GetProperty("type").GetString() != "selectboxes")
            return value.ValueKind == JsonValueKind.String && value.GetString() == "";
        Object(value, path, field.GetProperty("values").EnumerateArray().Select(v => v.GetProperty("value").GetString()!).ToArray());
        return value.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.False);
    }

    private static readonly JsonElement EmptyObject = CreateEmptyObject();
    private static JsonElement CreateEmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static void CheckSize(JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Undefined || Encoding.UTF8.GetByteCount(json.GetRawText()) > MaxBytes)
            Fail("$", "JSON exceeds the 256 KiB limit or is undefined.");
    }

    private static void Object(JsonElement value, string path, params string[] allowed)
    {
        if (value.ValueKind != JsonValueKind.Object) Fail(path, "Expected a JSON object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
            if (!seen.Add(property.Name) || !allowed.Contains(property.Name, StringComparer.Ordinal))
                Fail(path, $"Duplicate or unsupported property: {property.Name}.");
    }

    private static void Forbid(JsonElement value, string path, params string[] names)
    {
        foreach (var name in names)
            if (value.TryGetProperty(name, out _)) Fail(path, $"Property {name} is not valid for this component.");
    }

    private static JsonElement Required(JsonElement value, string name, string path) =>
        value.TryGetProperty(name, out var result) ? result : throw new ArgumentException($"{path}: Missing {name}.");

    private static string Text(JsonElement value, string name, string path)
    {
        var result = Required(value, name, path);
        if (result.ValueKind != JsonValueKind.String) Fail(path, $"{name} must be a string.");
        return result.GetString()!;
    }

    private static void OptionalBoolean(JsonElement value, string name, string path)
    {
        if (value.TryGetProperty(name, out var result) && result.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            Fail(path, $"{name} must be a boolean.");
    }

    private static int Length(JsonElement validation, string name, int fallback, string path)
    {
        if (validation.ValueKind != JsonValueKind.Object || !validation.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number is < 0 or > 10000)
            throw new ArgumentException($"{path}: {name} must be an integer between zero and 10000.");
        return number;
    }

    private static void PlainText(string text, string path)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000 || text.Contains('<') || text.Contains('>'))
            Fail(path, "Expected non-empty plain text, at most 2000 characters.");
    }

    private static void Identifier(string key, string path)
    {
        if (key.Length > 100 || !SafeKey().IsMatch(key) || key is "constructor" or "prototype" or "__proto__")
            Fail(path, "Invalid stable identifier.");
    }

    [GeneratedRegex(@"\A[a-zA-Z][a-zA-Z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SafeKey();

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Fail(string path, string message) => throw new ArgumentException($"{path}: {message}");
}
