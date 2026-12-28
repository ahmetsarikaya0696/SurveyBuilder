using System.Text.Json;

#if SURVEY_CLIENT
namespace SurveyBuilder.Client;
#else
namespace Survey.Core;
#endif

/// <summary>Named step or legacy page, addressed by its visible top-level component range.</summary>
public sealed record SurveyPage(string Key, string Title, int Skip, int Take);

/// <summary>The requested transition is not permitted by the persisted draft.</summary>
public sealed class SurveyStepIncompleteException() : ArgumentException("STEP_INCOMPLETE");

public static partial class SurveyContract
{
    // Cannot collide with a schema identifier. A saved final step is distinct from an unsaved final step.
    internal const string AllStepsSaved = "$complete";

    private static void ValidateSteps(JsonElement schema)
    {
        if (!schema.TryGetProperty("steps", out var steps)) return;
        if (steps.ValueKind != JsonValueKind.Array || steps.GetArrayLength() is < 1 or > MaxComponents)
            Fail("$.steps", "Provide between one and 200 steps.");
        var fields = schema.GetProperty("components");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var step in steps.EnumerateArray())
        {
            Object(step, "$.steps", "key", "title", "fields");
            var key = Text(step, "key", "$.steps");
            Identifier(key, "$.steps");
            if (!keys.Add(key)) Fail("$.steps", "Duplicate step key.");
            var path = "$.steps." + key;
            var title = Text(step, "title", path);
            PlainText(title, path);
            if (title.Length > 200) Fail(path, "Step titles are limited to 200 characters.");
            var members = Required(step, "fields", path);
            if (members.ValueKind != JsonValueKind.Array || members.GetArrayLength() == 0)
                Fail(path, "Steps must contain fields.");
            foreach (var member in members.EnumerateArray())
            {
                if (member.ValueKind != JsonValueKind.String || index >= fields.GetArrayLength() ||
                    member.GetString() != fields[index++].GetProperty("key").GetString())
                    Fail(path, "List each top-level field once in component order.");
            }
        }
        if (index != fields.GetArrayLength()) Fail("$.steps", "Every top-level field must be assigned to a step.");
    }

    internal static List<SurveyPage> Pages(JsonElement schema, IReadOnlyList<string> visible, int pageSize)
    {
        var pages = new List<SurveyPage>();
        if (schema.TryGetProperty("steps", out var steps))
        {
            var visibleKeys = visible.ToHashSet(StringComparer.Ordinal);
            var skip = 0;
            foreach (var step in steps.EnumerateArray())
            {
                var take = step.GetProperty("fields").EnumerateArray().Count(f => visibleKeys.Contains(f.GetString()!));
                if (take == 0) continue;
                pages.Add(new(step.GetProperty("key").GetString()!, step.GetProperty("title").GetString()!, skip, take));
                skip += take;
            }
        }
        else
        {
            pageSize = Math.Clamp(pageSize, 1, MaxComponents);
            for (var i = 0; i < visible.Count; i += pageSize)
                pages.Add(new(visible[i], "", i, Math.Min(pageSize, visible.Count - i)));
            if (pages.Count == 0) pages.Add(new("", "", 0, 0));
        }
        return pages;
    }

    private static string[] VisibleKeys(JsonElement schema, JsonElement answers) =>
        schema.GetProperty("components").EnumerateArray().Where(field => Visible(field, answers))
            .Select(field => field.GetProperty("key").GetString()!).ToArray();

    internal static int ResumePage(List<SurveyPage> pages, IReadOnlyList<string> visible, string? cursor, bool named)
    {
        if (named) return cursor == AllStepsSaved ? pages.Count - 1 : pages.FindIndex(p => p.Key == cursor);
        // A legacy host may have changed QuestionsPerStep since the draft was saved.
        return pages.FindIndex(p => visible.Skip(p.Skip).Take(p.Take).Contains(cursor, StringComparer.Ordinal));
    }

    /// <summary>Checks the current page's answers on the client. The server must additionally check the stored cursor.</summary>
    public static string ValidateStep(JsonElement schema, SaveSurveyStep step) =>
        CheckStep(schema, step, false, null, null, default);

    /// <summary>Validates the requested transition against server-owned progress from the same version and subject.</summary>
    public static string ValidateStep(JsonElement schema, SaveSurveyStep step, string? previousNextKey, JsonElement? previousAnswers, CancellationToken cancellationToken = default) =>
        CheckStep(schema, step, true, previousNextKey, previousAnswers, cancellationToken);

    private static string CheckStep(JsonElement schema, SaveSurveyStep step, bool enforceOrder, string? previousNextKey, JsonElement? previousAnswers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(step);
        ValidateSchema(schema, cancellationToken);
        CheckSize(step.Answers);
        if (step.Answers.ValueKind != JsonValueKind.Object || step.Step is < 0 or >= MaxComponents ||
            step.PageSize is < 1 or > MaxComponents) throw new ArgumentException("Invalid survey step.");
        var visible = VisibleKeys(schema, step.Answers);
        var pages = Pages(schema, visible, step.PageSize);
        var named = schema.TryGetProperty("steps", out _);
        if (step.Step >= pages.Count || visible.Length == 0) throw new SurveyStepIncompleteException();
        var page = pages[step.Step];
        if (enforceOrder)
        {
            if (previousAnswers is { } saved)
            {
                var oldVisible = VisibleKeys(schema, saved);
                var oldPages = Pages(schema, oldVisible, step.PageSize);
                var available = ResumePage(oldPages, oldVisible, previousNextKey, named);
                if (step.Step > available) throw new SurveyStepIncompleteException();
                if (named)
                {
                    // A navigation request cannot edit earlier answers and silently change its own visibility or ordinal.
                    // Saving the earlier step explicitly rewinds the cursor and invalidates all later completions.
                    if (oldPages[step.Step].Key != page.Key) throw new SurveyStepIncompleteException();
                    foreach (var key in oldVisible.Take(oldPages[step.Step].Skip))
                    {
                        var wasPresent = saved.TryGetProperty(key, out var original);
                        var present = step.Answers.TryGetProperty(key, out var current);
                        if (wasPresent != present || (present && !JsonElement.DeepEquals(original, current)))
                            throw new SurveyStepIncompleteException();
                    }
                }
            }
            else if (previousNextKey != null || step.Step != 0) throw new SurveyStepIncompleteException();
        }

        var through = visible.Take(page.Skip + page.Take).ToHashSet(StringComparer.Ordinal);
        Answers(schema.GetProperty("components"), step.Answers, "$answers", step.Answers, through, cancellationToken: cancellationToken);
        if (step.Step + 1 < pages.Count) return pages[step.Step + 1].Key;
        return named ? AllStepsSaved : page.Key;
    }

    /// <summary>Named steps require the exact saved final snapshot. Flat forms still support direct submission.</summary>
    public static void ValidateSubmission(JsonElement schema, JsonElement answers, string? previousNextKey, JsonElement? previousAnswers, CancellationToken cancellationToken = default)
    {
        ValidateAnswers(schema, answers, cancellationToken);
        if (schema.TryGetProperty("steps", out _) &&
            (previousNextKey != AllStepsSaved || previousAnswers is not { } saved || !JsonElement.DeepEquals(saved, answers)))
            throw new SurveyStepIncompleteException();
    }
}
