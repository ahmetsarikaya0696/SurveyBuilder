using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

public sealed partial class SurveyService
{
    /// <summary>Kaynak kodu yalnızca uygulamanın geliştirici uçlarından okunur.</summary>
    public async Task<RuleDocument> GetRulesAsync(Guid id, Guid versionId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await Load(db, id, ct, versionId);
        var version = FindVersion(row, versionId);
        var fields = Fields(Parse(version.SchemaJson).GetProperty("components"), "").ToArray();
        return new(row.Revision, version.Number, version.Title, version.Status == SurveyVersionStatus.Draft,
            version.RuleSource ?? "", fields);
    }

    /// <summary>Kontrol ve test yazma yapmaz. Kayıt güncel bir taslak ve derlenebilir kod gerektirir.</summary>
    public async Task<RuleFeedback> ReviewRulesAsync(Guid id, Guid versionId, RuleEdit edit, bool save, CancellationToken ct)
    {
        if (edit.Source is null || edit.Source.Length > RuleFeedback.MaxSourceLength)
            throw new ArgumentException("Validator en fazla 32768 karakter olabilir.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await Load(db, id, ct, versionId);
        if (row.Revision != edit.Revision) throw new DbUpdateConcurrencyException();
        var version = FindVersion(row, versionId);
        if (save && version.Status != SurveyVersionStatus.Draft)
            throw new SurveyConflictException("Yalnızca taslağın kuralları değiştirilebilir.");
        if (save && edit.Sample.HasValue) throw new ArgumentException("Örnek test ve kayıt ayrı işlemlerdir.");

        var schema = Parse(version.SchemaJson);
        var baseline = Array.Empty<AnswerIssue>();
        if (edit.Sample is { } sample)
        {
            try { SurveyContract.ValidateAnswers(schema, sample); }
            catch (ArgumentException error) { baseline = [new("$", error.Message)]; }
        }
        RuleOutput result = new([], []);
        if (!string.IsNullOrWhiteSpace(edit.Source))
        {
            var test = edit.Sample.HasValue && baseline.Length == 0;
            result = await RunRules(new(test ? "test" : "compile", schema, edit.Source, Answers: test ? edit.Sample : null), ct);
            if (!test) RequireBuildOutput(result);
        }
        if (!save || result.Diagnostics.Any(d => d.IsError))
            return new(result.Diagnostics, [..baseline, ..result.Issues]);
        version.RuleSource = string.IsNullOrWhiteSpace(edit.Source) ? null : edit.Source;
        row.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        return new(result.Diagnostics, [], row.Revision);
    }

    private static IEnumerable<RuleField> Fields(JsonElement components, string prefix)
    {
        foreach (var field in components.EnumerateArray())
        {
            var key = field.GetProperty("key").GetString()!;
            var path = prefix + key;
            var type = field.GetProperty("type").GetString();
            if (type == "container")
            {
                foreach (var child in Fields(field.GetProperty("components"), path + ".")) yield return child;
            }
            else
            {
                var choices = field.TryGetProperty("values", out var values)
                    ? values.EnumerateArray().Select(v => v.GetProperty("value").GetString()!).ToArray()
                    : null;
                var condition = field.TryGetProperty("conditional", out var visible)
                    ? new RuleCondition(visible.GetProperty("when").GetString()!, visible.GetProperty("eq").GetString()!)
                    : null;
                yield return new(path, type == "selectboxes" ? "string[]" : "string?", field.GetProperty("label").GetString()!, choices)
                    { Condition = condition };
            }
        }
    }

    private static VersionRow FindVersion(SurveyRow row, Guid versionId) =>
        row.Versions.SingleOrDefault(v => v.Id == versionId) ?? throw new KeyNotFoundException();

    private Task<RuleOutput> RunRules(RuleJob job, CancellationToken ct) =>
        (ruleRunner ?? throw new RuleRunnerUnavailableException()).RunAsync(job, ct);

    private static void RequireBuildOutput(RuleOutput result)
    {
        if (!result.Diagnostics.Any(d => d.IsError) && result.Assembly is not { Length: > 0 })
            throw new RuleRunnerUnavailableException();
    }
}
