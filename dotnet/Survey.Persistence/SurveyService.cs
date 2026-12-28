using System.Data;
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
/// The host authenticates the actor and checks permissions. The service enforces scope, grants and ownership.
/// </summary>
public sealed partial class SurveyService(IDbContextFactory<SurveyDbContext> factory, ApplicationScope scope, TimeProvider? clock = null, IRuleRunner? ruleRunner = null, SurveyFilePolicy? filePolicy = null)
{
    /// <summary>Preserve the original constructor for callers compiled against earlier releases.</summary>
    public SurveyService(IDbContextFactory<SurveyDbContext> factory, ApplicationScope scope, TimeProvider? clock, IRuleRunner? ruleRunner)
        : this(factory, scope, clock, ruleRunner, null) { }

    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>Creates a draft using the supported server schema contract.</summary>
    public async Task<StoredSurvey> CreateAsync(string title, JsonElement schema, CancellationToken cancellationToken = default)
    {
        SurveyContract.ValidateSchema(schema, cancellationToken);
        var aggregate = new SurveyDefinition(title, schema);
        var row = new SurveyRow { Id = aggregate.Id, ApplicationId = scope.ApplicationId, TenantId = scope.TenantId, Revision = Guid.NewGuid() };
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
        // History and reports never need the validator source or compiled assemblies.
        return await ScopedSurvey(db, id)
            .Select(s => new StoredSurvey(s.Id, s.ApplicationId, s.Revision,
                s.Versions.OrderBy(v => v.Number).Select(v => new SurveyVersionSnapshot(
                    v.Id, v.Number, v.Title, Parse(v.SchemaJson), v.Status, v.PublishedAt)).ToArray()))
            .SingleOrDefaultAsync(cancellationToken) ?? throw new KeyNotFoundException("Survey was not found.");
    }

    /// <summary>Edits the draft only if the caller's revision is still current.</summary>
    public Task<StoredSurvey> EditDraftAsync(Guid id, Guid expectedRevision, Guid versionId, string title,
        JsonElement schema, CancellationToken cancellationToken = default) =>
        Mutate(id, expectedRevision, survey =>
        {
            SurveyContract.ValidateSchema(schema, cancellationToken);
            survey.EditDraft(versionId, title, schema);
        }, cancellationToken);

    /// <summary>Publishes and closes the previous version within one database transaction.</summary>
    public Task<StoredSurvey> PublishAsync(Guid id, Guid expectedRevision, Guid versionId, CancellationToken cancellationToken = default) =>
        Mutate(id, expectedRevision, survey => survey.Publish(versionId, schema => SurveyContract.ValidateSchema(schema, cancellationToken), clock), cancellationToken, async row =>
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
    /// a different payload conflicts. Concurrent responses do not invalidate an editor revision.
    /// </summary>
    public async Task<ResponseReceipt> SubmitAsync(Guid surveyId, Guid versionId, string subjectId,
        JsonElement answers, CancellationToken cancellationToken = default) =>
        await SubmitDraftAsync(surveyId, versionId, subjectId, answers, null, cancellationToken);

    /// <summary>Commit a final response and delete its matching draft in the same transaction.</summary>
    public Task<ResponseReceipt> SubmitDraftAsync(Guid surveyId, Guid versionId, string subjectId,
        JsonElement answers, Guid? revision, CancellationToken cancellationToken = default) =>
        RetryDeadlockAsync(() => SubmitOnceAsync(surveyId, versionId, subjectId, answers, revision, cancellationToken), cancellationToken);

    private async Task<ResponseReceipt> SubmitOnceAsync(Guid surveyId, Guid versionId, string subjectId,
        JsonElement answers, Guid? revision, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
        if (subjectId != subjectId.Trim()) throw new ArgumentException("Subject cannot have surrounding whitespace.", nameof(subjectId));
        if (subjectId.Length > 200) throw new ArgumentException("Subject exceeds 200 characters.", nameof(subjectId));
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var target = AccessibleVersions(db, subjectId).Where(v => v.SurveyId == surveyId && v.Id == versionId);
        var version = await target.Select(v => new
        {
            v.Status, v.SchemaJson, HasRules = v.RuleSource != null, v.RuleAssembly
        }).SingleOrDefaultAsync(cancellationToken) ?? throw new KeyNotFoundException("Survey version was not found.");
        var schema = Parse(version.SchemaJson);
        SurveyContract.ValidateAnswers(schema, answers, cancellationToken);
        var previous = db.Responses.AsNoTracking()
            .Where(r => r.VersionId == versionId && r.SubjectId == subjectId);
        var existing = await previous.SingleOrDefaultAsync(cancellationToken);
        if (existing is not null) return RetryReceipt(existing, answers);
        if (version.Status != SurveyVersionStatus.Published)
            throw new SurveyConflictException("The survey version is not accepting responses.");
        await ValidateExtensionsAsync(surveyId, versionId, answers, cancellationToken);
        if (version.HasRules)
        {
            if (version.RuleAssembly is not { Length: > 0 }) throw new RuleRunnerUnavailableException();
            var result = await RunRules(new("run", Assembly: version.RuleAssembly, Answers: answers), cancellationToken);
            if (result.Diagnostics.Any(d => d.IsError)) throw new RuleRunnerUnavailableException();
            if (result.Issues.Length != 0) throw new InvalidSurveyAnswersException(result.Issues);
        }
        var response = new ResponseRow
        {
            Id = Guid.NewGuid(), VersionId = versionId, SubjectId = subjectId, OrganizationId = scope.OrganizationId,
            AnswersJson = answers.GetRawText(), SubmittedAt = clock.GetUtcNow()
        };
        // Kurallar çalışırken kilit tutma. Kısa işlem boyunca sürümün ve uygulamanın
        // açık kaldığını doğrula. Başka katılımcıların kayıtları taslak revizyonunu değiştirmez.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await RequireRespondentAsync(db, surveyId, versionId, subjectId, cancellationToken);
            if (!await target.AnyAsync(v => v.Status == SurveyVersionStatus.Published, cancellationToken))
                throw new DbUpdateConcurrencyException("Survey closed during submission.");
            var winner = await previous.SingleOrDefaultAsync(cancellationToken);
            if (winner != null) return RetryReceipt(winner, answers);
            var draft = await CurrentDraft(db, versionId, subjectId, revision, cancellationToken);
            if (schema.TryGetProperty("steps", out _))
                SurveyContract.ValidateSubmission(schema, answers, draft?.NextKey, draft == null ? null : Parse(draft.AnswersJson), cancellationToken);
            await BindFilesAsync(db, versionId, subjectId, schema, answers, cancellationToken);
            if (draft != null) db.Drafts.Remove(draft);
            db.Responses.Add(response);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Receipt(response);
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && !IsDeadlock(error))
        {
            // Tekil indeks yarışını kazanan kaydı yalnızca aynı uygulama ve kullanıcı için oku.
            var winner = await previous.Where(r => target.Any(v => v.Id == r.VersionId))
                .SingleOrDefaultAsync(cancellationToken);
            if (winner is null) throw;
            return RetryReceipt(winner, answers);
        }
    }

    private ResponseReceipt RetryReceipt(ResponseRow existing, JsonElement answers)
    {
        if (existing.OrganizationId != scope.OrganizationId) throw new KeyNotFoundException();
        if (!JsonNode.DeepEquals(JsonNode.Parse(existing.AnswersJson), JsonNode.Parse(answers.GetRawText())))
            throw new SurveyConflictException("This subject already submitted different answers.");
        return Receipt(existing);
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
        db.Surveys.Where(s => s.Id == id && s.ApplicationId == scope.ApplicationId && s.TenantId == scope.TenantId &&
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
        return await db.Surveys.AsNoTracking().Where(s => s.ApplicationId == scope.ApplicationId && s.TenantId == scope.TenantId)
            .OrderBy(s => s.Id).Skip(skip).Take(take)
            .Select(s => new SurveySummary(s.Id, s.Versions.OrderByDescending(v => v.Number).Select(v => v.Title).First()))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Returns the published version only, without exposing draft/history to respondents.</summary>
    public async Task<SurveyVersionSnapshot> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await AccessibleVersions(db, scope.UserId)
            .Where(v => v.SurveyId == id && v.Status == SurveyVersionStatus.Published)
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
