using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

public sealed partial class SurveyService
{
    private static void RequireSubject(string subject)
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 200 || subject != subject.Trim())
            throw new ArgumentException("Invalid subject.");
    }

    /// <summary>One scoped read for the current draft or the receipt of a completed response.</summary>
    public async Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, string subject, CancellationToken ct = default)
    {
        RequireSubject(subject);
        await using var db = await factory.CreateDbContextAsync(ct);
        var result = await AccessibleVersions(db, subject).Where(v => v.SurveyId == id && v.Id == versionId)
            .Select(v => new
            {
                v.Status,
                Receipt = db.Responses.Where(r => r.VersionId == v.Id && r.SubjectId == subject && r.OrganizationId == scope.OrganizationId).Select(r => (Guid?)r.Id).FirstOrDefault(),
                Draft = db.Drafts.FirstOrDefault(d => d.VersionId == v.Id && d.SubjectId == subject && d.OrganizationId == scope.OrganizationId)
            }).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException();
        if (result.Receipt is Guid receipt) return new(versionId, null, null, Parse("{}"), receipt);
        if (result.Status != SurveyVersionStatus.Published) throw new SurveyConflictException("Survey is closed.");
        return new(versionId, result.Draft?.Revision, result.Draft?.NextKey, Parse(result.Draft?.AnswersJson ?? "{}"), null);
    }

    /// <summary>Save an answer snapshot only if its revision is still current and the version accepts responses.</summary>
    public Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, string subject, SaveSurveyStep step, CancellationToken ct = default) =>
        RetryDeadlockAsync(() => SaveStepOnceAsync(id, versionId, subject, step, ct), ct);

    private async Task<SurveyProgress> SaveStepOnceAsync(Guid id, Guid versionId, string subject, SaveSurveyStep step, CancellationToken ct)
    {
        RequireSubject(subject);
        ArgumentNullException.ThrowIfNull(step);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var version = await AccessibleVersions(db, subject).Where(v => v.SurveyId == id && v.Id == versionId)
            .Select(v => new { v.Status, v.SchemaJson }).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException();
        if (version.Status != SurveyVersionStatus.Published ||
            await db.Responses.AnyAsync(r => r.VersionId == versionId && r.SubjectId == subject, ct))
            throw new SurveyConflictException("Survey is closed or already submitted.");
        var row = await CurrentDraft(db, versionId, subject, step.Revision, ct);
        var schema = Parse(version.SchemaJson);
        var key = SurveyContract.ValidateStep(schema, step, row?.NextKey, row == null ? null : Parse(row.AnswersJson), ct);
        await BindFilesAsync(db, versionId, subject, schema, step.Answers, ct);
        if (row is null)
        {
            row = new() { VersionId = versionId, SubjectId = subject, OrganizationId = scope.OrganizationId };
            db.Drafts.Add(row);
        }
        row.Revision = Guid.NewGuid();
        row.NextKey = key;
        row.AnswersJson = step.Answers.GetRawText();
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(versionId, row.Revision, key, step.Answers.Clone(), null);
    }


    // SQL Server error 1205 guarantees the victim transaction was rolled back.
    // Only this error is retried, from a fresh context, rechecking ownership, version and revision.
    private static bool IsDeadlock(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1205 }) return true;
        return false;
    }

    private static async Task<T> RetryDeadlockAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return await operation(); }
            catch (Exception error) when (attempt < 3 && IsDeadlock(error))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (1 << attempt)), ct);
            }
        }
    }

    private async Task<ResponseDraftRow?> CurrentDraft(SurveyDbContext db, Guid versionId, string subject, Guid? expected, CancellationToken ct)
    {
        var row = await db.Drafts.SingleOrDefaultAsync(d => d.VersionId == versionId && d.SubjectId == subject, ct);
        if (row != null && row.OrganizationId != scope.OrganizationId) throw new KeyNotFoundException();
        if (row?.Revision != expected) throw new SurveyConflictException("Draft changed. Reload before continuing.");
        return row;
    }
}
