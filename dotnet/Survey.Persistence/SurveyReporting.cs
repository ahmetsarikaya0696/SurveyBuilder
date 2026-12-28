using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Survey.Persistence;

/// <summary>A response visible only through an application-authorized management query.</summary>
public sealed record SurveyResponse(Guid Id, string SubjectId, DateTimeOffset SubmittedAt, JsonElement Answers)
{
    /// <summary>Original immutable version, supplied only by the respondent read endpoint.</summary>
    public JsonElement? Schema { get; init; }
    /// <summary>Original title, including after closure.</summary>
    public string? Title { get; init; }
}
/// <summary>Bounded page of responses; Total is a count, not an inferred completion rate.</summary>
public sealed record ResponsePage(long Total, IReadOnlyList<SurveyResponse> Items);
/// <summary>Per-question observed counts; choice values retain their version-specific identities.</summary>
public sealed record QuestionStatistics(string Key, string Label, long Answered, IReadOnlyDictionary<string, long> Choices);
/// <summary>Aggregate statistics for one immutable survey version.</summary>
public sealed record SurveyStatistics(Guid VersionId, long Responses, IReadOnlyList<QuestionStatistics> Questions);

/// <summary>Application-scoped management reports. Does not load all response bodies into memory.</summary>
public sealed class SurveyReporting(IDbContextFactory<SurveyDbContext> factory, ApplicationScope scope)
{
    /// <summary>Loads a bounded page after checking version ownership. Page size is capped to bound JSON payloads.</summary>
    public async Task<ResponsePage> GetResponsesAsync(Guid surveyId, Guid versionId, int skip = 0, int take = 10, CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(take), "Use skip >= 0 and take between 1 and 10.");
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        if (!await Version(db, surveyId, versionId).AnyAsync(cancellationToken))
            throw new KeyNotFoundException("Survey version was not found.");
        var query = db.Responses.AsNoTracking().Where(r => r.VersionId == versionId);
        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderBy(r => r.Id).Skip(skip).Take(take).ToListAsync(cancellationToken);
        return new(total, rows.Select(r => new SurveyResponse(r.Id, r.SubjectId, r.SubmittedAt, Parse(r.AnswersJson))).ToArray());
    }

    /// <summary>Streams answers and computes only observable counts, preserving bounded aggregation memory.</summary>
    public async Task<SurveyStatistics> GetStatisticsAsync(Guid surveyId, Guid versionId, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var schema = await Version(db, surveyId, versionId).Select(v => v.SchemaJson)
            .SingleOrDefaultAsync(cancellationToken) ?? throw new KeyNotFoundException("Survey version was not found.");
        var fields = Fields(Parse(schema).GetProperty("components"), "").ToArray();
        var answered = new long[fields.Length];
        var choices = fields.Select(f => f.Field.TryGetProperty("values", out var values)
            ? values.EnumerateArray().ToDictionary(v => v.GetProperty("value").GetString()!, _ => 0L)
            : new Dictionary<string, long>()).ToArray();
        long total = 0;
        await foreach (var json in db.Responses.AsNoTracking().Where(r => r.VersionId == versionId)
            .Select(r => r.AnswersJson).AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            total++;
            using var document = JsonDocument.Parse(json);
            for (var i = 0; i < fields.Length; i++)
            {
                var value = ValueAt(document.RootElement, fields[i].Path);
                if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    answered[i]++;
                    if (choices[i].ContainsKey(value.GetString()!)) choices[i][value.GetString()!]++;
                }
                else if (value.ValueKind == JsonValueKind.Object)
                {
                    var any = false;
                    foreach (var key in choices[i].Keys.ToArray())
                        if (value.TryGetProperty(key, out var selected) && selected.ValueKind == JsonValueKind.True) { choices[i][key]++; any = true; }
                    if (any) answered[i]++;
                }
            }
        }
        return new(versionId, total, fields.Select((f, i) => new QuestionStatistics(f.Path, f.Field.GetProperty("label").GetString()!, answered[i], choices[i])).ToArray());
    }

    /// <summary>Exports exactly the supplied response page; quotes every cell and neutralizes spreadsheet formulas.</summary>
    public static string ToCsv(ResponsePage page)
    {
        var csv = new StringBuilder("Id,SubjectId,SubmittedAt,AnswersJson\r\n");
        foreach (var response in page.Items)
            csv.AppendJoin(',', Cell(response.Id.ToString()), Cell(response.SubjectId), Cell(response.SubmittedAt.ToString("O")), Cell(response.Answers.GetRawText())).Append("\r\n");
        return csv.ToString();
    }

    private static string Cell(string value)
    {
        var start = value.TrimStart();
        if (start.Length > 0 && "=+-@".Contains(start[0]) || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private IQueryable<VersionRow> Version(SurveyDbContext db, Guid surveyId, Guid versionId) =>
        db.Versions.Where(v => v.Id == versionId && v.SurveyId == surveyId &&
            db.Surveys.Any(s => s.Id == surveyId && s.ApplicationId == scope.ApplicationId && s.TenantId == scope.TenantId &&
                db.Applications.Any(a => a.Id == s.ApplicationId && a.IsEnabled)));

    private static IEnumerable<(string Path, JsonElement Field)> Fields(JsonElement components, string prefix)
    {
        foreach (var field in components.EnumerateArray())
        {
            var path = prefix + field.GetProperty("key").GetString();
            if (field.GetProperty("type").GetString() == "container")
                foreach (var child in Fields(field.GetProperty("components"), path + ".")) yield return child;
            else yield return (path, field);
        }
    }
    private static JsonElement ValueAt(JsonElement value, string path)
    {
        foreach (var part in path.Split('.'))
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out value)) return default;
        return value;
    }
    private static JsonElement Parse(string json) { using var document = JsonDocument.Parse(json); return document.RootElement.Clone(); }
}
