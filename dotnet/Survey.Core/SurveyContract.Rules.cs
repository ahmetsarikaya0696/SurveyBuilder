using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

#if SURVEY_CLIENT
namespace SurveyBuilder.Client;
#else
namespace Survey.Core;
#endif

/// <summary>Version-specific server limits for a file answer. Storage must independently verify ownership and content.</summary>
public sealed record SurveyFileFieldSpec(string Key, int MaxSizeBytes, IReadOnlyList<string> AllowedExtensions);

public static partial class SurveyContract
{
    private const int MaxFileBytes = 5 * 1024 * 1024;
    private static readonly IReadOnlyList<string> FileExtensions = Array.AsReadOnly<string>([".jpg", ".jpeg", ".png", ".pdf"]);

    /// <summary>Reads the file policies of a previously validated version.</summary>
    public static IReadOnlyList<SurveyFileFieldSpec> FileFields(JsonElement schema)
    {
        var files = new List<SurveyFileFieldSpec>();
        foreach (var field in schema.GetProperty("components").EnumerateArray())
        {
            if (field.GetProperty("type").GetString() != "file") continue;
            var key = field.GetProperty("key").GetString()!;
            files.Add(FilePolicy(key, field.TryGetProperty("validate", out var rules) ? rules : EmptyObject));
        }
        return files;
    }

    private static SurveyFileFieldSpec FilePolicy(string key, JsonElement rules)
    {
        var limit = MaxFileBytes;
        if (rules.TryGetProperty("maxSizeBytes", out var bytes) &&
            (bytes.ValueKind != JsonValueKind.Number || !bytes.TryGetInt32(out limit) || limit is < 1 or > MaxFileBytes))
            Fail(key, "File size must be between one byte and 5 MiB.");

        if (!rules.TryGetProperty("allowedExtensions", out var extensions))
            return new(key, limit, FileExtensions);
        if (extensions.ValueKind != JsonValueKind.Array || extensions.GetArrayLength() is < 1 or > 4)
            Fail(key, "Choose at least one supported file extension.");
        var allowed = new List<string>();
        foreach (var item in extensions.EnumerateArray())
        {
            var extension = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (extension is null || !FileExtensions.Contains(extension) || allowed.Contains(extension))
                Fail(key, "Unsupported or duplicate file extension.");
            allowed.Add(extension);
        }
        return new(key, limit, allowed);
    }

    private static void ValidateRules(string type, JsonElement rules, string path)
    {
        switch (type)
        {
            case "textfield" or "textarea":
                Object(rules, path, "required", "requiredIf", "minLength", "maxLength", "regex");
                if (Length(rules, "minLength", 0, path) > Length(rules, "maxLength", 10000, path))
                    Fail(path, "Minimum length exceeds maximum length.");
                if (rules.TryGetProperty("regex", out _)) _ = Pattern(rules, path);
                break;
            case "number" or "date":
                Object(rules, path, "required", "requiredIf", "min", "max", "compare");
                var min = Bound(type, rules, "min", path);
                var max = Bound(type, rules, "max", path);
                if (min > max) Fail(path, "Minimum exceeds maximum.");
                if (rules.TryGetProperty("compare", out var compare))
                {
                    Object(compare, path, "field", "op");
                    if (Text(compare, "op", path) is not ("eq" or "neq" or "gt" or "gte" or "lt" or "lte"))
                        Fail(path, "Unsupported comparison operator.");
                }
                break;
            case "selectboxes":
                Object(rules, path, "required", "requiredIf", "minSelections", "maxSelections", "exclusiveValue");
                break;
            case "file":
                Object(rules, path, "required", "requiredIf", "maxSizeBytes", "allowedExtensions");
                _ = FilePolicy(path, rules);
                break;
            default:
                Object(rules, path, "required", "requiredIf");
                break;
        }
        OptionalBoolean(rules, "required", path);
        if (rules.TryGetProperty("requiredIf", out var condition))
            Object(condition, path, "when", "eq");
    }

    private static void ValidateSelectionRules(JsonElement rules, HashSet<string> choices, string path)
    {
        var available = choices.Count;
        if (rules.TryGetProperty("exclusiveValue", out _))
        {
            if (!choices.Contains(Text(rules, "exclusiveValue", path)))
                Fail(path, "Exclusive value must match a choice.");
            available--;
        }
        var min = Length(rules, "minSelections", 1, path);
        var max = Length(rules, "maxSelections", available, path);
        if (min < 1 || min > max || max > available)
            Fail(path, "Selection limits must be positive, ordered and within the non-exclusive choices.");
    }

    private static void ValidateSelection(JsonElement rules, JsonElement value, int count, string path, bool enforceMinimum)
    {
        if (rules.TryGetProperty("exclusiveValue", out var exclusive) &&
            value.TryGetProperty(exclusive.GetString()!, out var other) && other.GetBoolean())
        {
            if (count != 1) Fail(path, "Exclusive choice must be selected alone.");
            return;
        }
        // A partial answer on a later page can still be completed when that page is reached.
        if (enforceMinimum && rules.TryGetProperty("minSelections", out var min) && count < min.GetInt32())
            Fail(path, "Too few choices selected.");
        if (rules.TryGetProperty("maxSelections", out var max) && count > max.GetInt32())
            Fail(path, "Too many choices selected.");
    }

    private static Regex Pattern(JsonElement rules, string path)
    {
        var pattern = Text(rules, "regex", path);
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 500)
            Fail(path, "Pattern must contain one to 500 characters.");
        try
        {
            return new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            throw new ArgumentException($"{path}: Invalid or unsupported regular expression.");
        }
    }

    private static decimal? Bound(string type, JsonElement rules, string name, string path) =>
        rules.TryGetProperty(name, out _) ? Scalar(type, Text(rules, name, path), path) : null;

    private static decimal Scalar(string type, string text, string path)
    {
        if (type == "date")
        {
            if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                Fail(path, "Expected a valid yyyy-MM-dd date.");
            return day.DayNumber;
        }

        // Reject excess precision rather than rounding a user value at the range boundary.
        if (text.Length > 30 || !DecimalText().IsMatch(text) || text.Count(char.IsAsciiDigit) > 28 ||
            !decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            throw new ArgumentException($"{path}: Expected a decimal number with at most 28 digits.");
        return number;
    }

    [GeneratedRegex(@"\A-?[0-9]+(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalText();

    private static void ValidateValue(string type, JsonElement rules, string text, string path, JsonElement answers, bool enforceCompare)
    {
        if (type == "file")
        {
            if (text.Length != 36 || !Guid.TryParseExact(text, "D", out var id) || id == Guid.Empty)
                Fail(path, "Expected a file identifier.");
            return;
        }
        if (type is "number" or "date")
        {
            var value = Scalar(type, text, path);
            if (rules.ValueKind != JsonValueKind.Object) return;
            if (value < Bound(type, rules, "min", path) || value > Bound(type, rules, "max", path))
                Fail(path, "Answer is outside the allowed range.");
            // Revalidate dependent fields when their step is revisited or on final submission.
            if (!enforceCompare || !rules.TryGetProperty("compare", out var compare)) return;
            var source = ValueAt(answers, compare.GetProperty("field").GetString()!);
            if (source.ValueKind != JsonValueKind.String || source.GetString() == "")
                Fail(path, "The comparison field must be answered.");
            var other = Scalar(type, source.GetString()!, path);
            var ok = compare.GetProperty("op").GetString() switch
            {
                "eq" => value == other,
                "neq" => value != other,
                "gt" => value > other,
                "gte" => value >= other,
                "lt" => value < other,
                "lte" => value <= other,
                _ => false
            };
            if (!ok) Fail(path, "Answer does not satisfy the comparison rule.");
            return;
        }
        if (rules.ValueKind == JsonValueKind.Object && rules.TryGetProperty("regex", out _))
        {
            try
            {
                if (!Pattern(rules, path).IsMatch(text)) Fail(path, "Answer does not match the required format.");
            }
            catch (RegexMatchTimeoutException) { Fail(path, "Pattern evaluation timed out."); }
        }
    }
}
