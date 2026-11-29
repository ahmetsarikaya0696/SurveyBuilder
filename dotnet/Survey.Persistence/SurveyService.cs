using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

/// <summary>Survey snapshot with an opaque concurrency token to round-trip on mutations.</summary>
public sealed record StoredSurvey(Guid Id, Guid ApplicationId, Guid Revision, IReadOnlyList<SurveyVersionSnapshot> Versions);

/// <summary>Stable receipt returned on initial submission and identical retries.</summary>
public sealed record ResponseReceipt(Guid Id, Guid VersionId, DateTimeOffset SubmittedAt);

/// <summary>
/// Application commands using EF Core directly. Each command owns a fresh context and one atomic save.
/// Authentication and survey access checks belong to the host; subjectId must come from its trusted identity.
/// </summary>
public sealed partial class SurveyService(IDbContextFactory<SurveyDbContext> factory, ApplicationScope scope, TimeProvider? clock = null, IRuleRunner? ruleRunner = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>Creates a draft using the supported server schema contract.</summary>
    public async Task<StoredSurvey> CreateAsync(string title, JsonElement schema, CancellationToken cancellationToken = default)
    {
        SurveyContract.ValidateSchema(schema);
        var aggregate = new SurveyDefinition(title, schema);
        var row = new SurveyRow { Id = aggregate.Id, ApplicationId = scope.ApplicationId, Revision = Guid.NewGuid() };
        Apply(row, aggregate);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await RequireApplication(db, cancellationToken);
        db.Surveys.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return Snapshot(row);
    }

    /// <summary>Loads a detached version history for an authorized caller.</summary>
    public async Task<StoredSurvey> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return Snapshot(await Load(db, id, cancellationToken));
    }

    /// <summary>Edits the draft only if the caller's revision is still current.</summary>
    public Task<StoredSurvey> EditDraftAsync(Guid id, Guid expectedRevision, Guid versionId, string title,
        JsonElement schema, CancellationToken cancellationToken = default) =>
        Mutate(id, expectedRevision, survey =>
        {
            SurveyContract.ValidateSchema(schema);
            survey.EditDraft(versionId, title, schema);
        }, cancellationToken);

    /// <summary>Publishes and closes the previous version within one database transaction.</summary>
    public Task<StoredSurvey> PublishAsync(Guid id, Guid expectedRevision, Guid versionId, CancellationToken cancellationToken = default) =>
        Mutate(id, expectedRevision, survey => survey.Publish(versionId, SurveyContract.ValidateSchema, clock), cancellationToken, async row =>
        {
            var version = FindVersion(row, versionId);
            if (version.RuleSource is null) return;
            var result = await RunRules(new("compile", Parse(version.SchemaJson), version.RuleSource), cancellationToken);
            RequireBuildOutput(result);
            if (result.Diagnostics.Any(d => d.IsError)) throw new RuleCompilationException();
            version.RuleAssembly = result.Assembly;
        });

    /// <summary>Creates a new draft from the latest version.</summary>
    public Task<StoredSurvey> StartRevisionAsync(Guid id, Guid expectedRevision, CancellationToken cancellationToken = default) =>
        Mutate(id, expectedRevision, survey => survey.StartRevision(), cancellationToken);

    /// <summary>Stops new submissions while retaining the version and its responses.</summary>
    public Task<StoredSurvey> CloseAsync(Guid id, Guid expectedRevision, Guid versionId, CancellationToken cancellationToken = default) =>
        Mutate(id, expectedRevision, survey => survey.Close(versionId), cancellationToken);

    /// <summary>
    /// Accepts one response per authenticated subject per version. An identical retry returns the receipt;
    /// a different payload conflicts. Concurrent writes may throw DbUpdateConcurrencyException: reload and retry.
    /// </summary>
    public async Task<ResponseReceipt> SubmitAsync(Guid surveyId, Guid versionId, string subjectId,
        JsonElement answers, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
        if (subjectId != subjectId.Trim()) throw new ArgumentException("Subject cannot have surrounding whitespace.", nameof(subjectId));
        if (subjectId.Length > 200) throw new ArgumentException("Subject exceeds 200 characters.", nameof(subjectId));
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var survey = await Load(db, surveyId, cancellationToken, versionId);
        var version = survey.Versions.SingleOrDefault(v => v.Id == versionId)
            ?? throw new KeyNotFoundException("Survey version was not found.");
        var schema = Parse(version.SchemaJson);
        SurveyContract.ValidateAnswers(schema, answers);
        var existing = await db.Responses.SingleOrDefaultAsync(
            r => r.VersionId == versionId && r.SubjectId == subjectId, cancellationToken);
        if (existing is not null)
        {
            if (!JsonNode.DeepEquals(JsonNode.Parse(existing.AnswersJson), JsonNode.Parse(answers.GetRawText())))
                throw new SurveyConflictException("This subject already submitted different answers.");
            return Receipt(existing);
        }
        if (version.Status != SurveyVersionStatus.Published)
            throw new SurveyConflictException("The survey version is not accepting responses.");
        if (version.RuleSource is not null)
        {
            if (version.RuleAssembly is not { Length: > 0 }) throw new RuleRunnerUnavailableException();
            var result = await RunRules(new("run", Assembly: version.RuleAssembly, Answers: answers), cancellationToken);
            if (result.Diagnostics.Any(d => d.IsError)) throw new RuleRunnerUnavailableException();
            if (result.Issues.Length != 0) throw new InvalidSurveyAnswersException(result.Issues);
        }
        var response = new ResponseRow
        {
            Id = Guid.NewGuid(), VersionId = versionId, SubjectId = subjectId,
            AnswersJson = answers.GetRawText(), SubmittedAt = clock.GetUtcNow()
        };
        // Touch the same concurrency token as publication/closure. A racing closure or submission
        // causes the entire save (including an inserted response) to roll back, never a partial write.
        survey.Revision = Guid.NewGuid();
        db.Responses.Add(response);
        await db.SaveChangesAsync(cancellationToken);
        return Receipt(response);
    }

    private async Task<StoredSurvey> Mutate(Guid id, Guid expectedRevision, Action<SurveyDefinition> action, CancellationToken cancellationToken, Func<SurveyRow, Task>? prepare = null)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await Load(db, id, cancellationToken);
        if (row.Revision != expectedRevision) throw new DbUpdateConcurrencyException("Survey was changed. Reload before retrying.");
        var aggregate = new SurveyDefinition(row.Id, Snapshot(row).Versions);
        action(aggregate);
        if (prepare is not null) await prepare(row);
        Apply(row, aggregate);
        row.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(cancellationToken);
        return Snapshot(row);
    }

    private IQueryable<SurveyRow> ScopedSurvey(SurveyDbContext db, Guid id) =>
        db.Surveys.Where(s => s.Id == id && s.ApplicationId == scope.ApplicationId &&
            db.Applications.Any(a => a.Id == s.ApplicationId && a.IsEnabled));

    private async Task<SurveyRow> Load(SurveyDbContext db, Guid id, CancellationToken ct, Guid? versionId = null)
    {
        var query = ScopedSurvey(db, id);
        query = versionId is Guid version
            ? query.Include(s => s.Versions.Where(v => v.Id == version))
            : query.Include(s => s.Versions);
        return await query.SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Survey was not found.");
    }

    private async Task RequireApplication(SurveyDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Applications.AnyAsync(a => a.Id == scope.ApplicationId && a.IsEnabled, cancellationToken))
            throw new KeyNotFoundException("Application was not found or is disabled.");
    }

    /// <summary>Lists only surveys belonging to the authenticated application with bounded pagination.</summary>
    public async Task<IReadOnlyList<SurveySummary>> ListAsync(int skip = 0, int take = 25, CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(take), "Use skip >= 0 and take between 1 and 100.");
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await RequireApplication(db, cancellationToken);
        return await db.Surveys.AsNoTracking().Where(s => s.ApplicationId == scope.ApplicationId)
            .OrderBy(s => s.Id).Skip(skip).Take(take)
            .Select(s => new SurveySummary(s.Id, s.Versions.OrderByDescending(v => v.Number).Select(v => v.Title).First()))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Returns the published version only, without exposing draft/history to respondents.</summary>
    public async Task<SurveyVersionSnapshot> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await ScopedSurvey(db, id).SelectMany(s => s.Versions)
            .Where(v => v.Status == SurveyVersionStatus.Published)
            .Select(v => new SurveyVersionSnapshot(v.Id, v.Number, v.Title, Parse(v.SchemaJson), v.Status, v.PublishedAt))
            .SingleOrDefaultAsync(cancellationToken) ?? throw new KeyNotFoundException("No published version was found.");
    }

    private static void Apply(SurveyRow row, SurveyDefinition aggregate)
    {
        foreach (var snapshot in aggregate.Versions)
        {
            var version = row.Versions.SingleOrDefault(v => v.Id == snapshot.Id);
            if (version is null)
            {
                version = new VersionRow
                {
                    Id = snapshot.Id, SurveyId = row.Id, Number = snapshot.Number,
                    RuleSource = row.Versions.MaxBy(v => v.Number)?.RuleSource
                };
                row.Versions.Add(version);
            }
            version.Title = snapshot.Title;
            version.SchemaJson = snapshot.Schema.GetRawText();
            version.Status = snapshot.Status;
            version.PublishedAt = snapshot.PublishedAt;
        }
    }

    private static StoredSurvey Snapshot(SurveyRow row) => new(row.Id, row.ApplicationId, row.Revision,
        row.Versions.OrderBy(v => v.Number).Select(v => new SurveyVersionSnapshot(
            v.Id, v.Number, v.Title, Parse(v.SchemaJson), v.Status, v.PublishedAt)).ToArray());

    private static JsonElement Parse(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }
    private static ResponseReceipt Receipt(ResponseRow row) => new(row.Id, row.VersionId, row.SubmittedAt);
}

/// <summary>Application-scoped list entry, excluding schema and response data.</summary>
public sealed record SurveySummary(Guid Id, string Title);
