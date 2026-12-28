using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

public sealed partial class SurveyService
{
    private IQueryable<SurveyFileRow> OwnFiles(SurveyDbContext db, Guid versionId, string subject) =>
        db.Set<SurveyFileRow>().Where(f => f.VersionId == versionId && f.SubjectId == subject &&
            f.OrganizationId == scope.OrganizationId);

    /// <summary>Accepts a file only for an assigned, published version and a matching file field.</summary>
    public async Task<Guid> UploadFileAsync(Guid id, Guid versionId, string subject, string questionKey,
        string fileName, Stream content, CancellationToken ct = default)
    {
        RequireSubject(subject);
        var policy = filePolicy ?? throw new SurveyFileUnavailableException();
        await using var db = await factory.CreateDbContextAsync(ct);
        var published = AccessibleVersions(db, subject)
            .Where(v => v.SurveyId == id && v.Id == versionId && v.Status == SurveyVersionStatus.Published);
        var schema = await published.Select(v => v.SchemaJson).SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException();
        var field = SurveyContract.FileFields(Parse(schema)).SingleOrDefault(f => f.Key == questionKey)
            ?? throw new ArgumentException("Unknown file field.");
        var (bytes, mime) = await policy.ValidateAsync(fileName, content, field.AllowedExtensions, field.MaxSizeBytes, ct);
        var now = clock.GetUtcNow();
        var row = new SurveyFileRow
        {
            Id = Guid.NewGuid(), SubjectId = subject, OrganizationId = scope.OrganizationId, VersionId = versionId,
            QuestionKey = questionKey, OriginalFileName = fileName, ContentType = mime, SizeBytes = bytes.Length,
            Sha256 = SHA256.HashData(bytes), UploadedAtUtc = now, CollectAfterUtc = now.AddDays(1),
            Scanned = policy.Scanned, State = SurveyFileState.Staging
        };

        // Reserve metadata before any physical write. A crash can always be recovered by the cleaner.
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            await RequireRespondentAsync(db, id, versionId, subject, ct);
            if (!await published.AnyAsync(ct) ||
                await db.Responses.AnyAsync(r => r.VersionId == versionId && r.SubjectId == subject, ct))
                throw new SurveyConflictException("Survey is closed or already submitted.");
            if (await OwnFiles(db, versionId, subject).CountAsync(f => f.QuestionKey == questionKey &&
                f.State != SurveyFileState.Bound, ct) >= 5)
                throw new SurveyConflictException("Remove unused uploads before adding another file.");
            db.Add(row);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        try
        {
            try { await policy.Storage.SaveAsync(row.Id, bytes, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { throw new SurveyFileUnavailableException(); }
            row.State = SurveyFileState.Available;
            await db.SaveChangesAsync(ct);
            return row.Id;
        }
        catch
        {
            // The caller may have cancelled. Best-effort compensation has its own bounded lifetime.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await policy.Storage.DeleteAsync(row.Id, cleanup.Token);
                await db.Set<SurveyFileRow>().Where(f => f.Id == row.Id && f.State == SurveyFileState.Staging)
                    .ExecuteDeleteAsync(cleanup.Token);
            }
            catch (Exception) { /* The reserved row remains eligible for scheduled cleanup. */ }
            throw;
        }
    }

    /// <summary>Returns a scoped attachment after checking content integrity.</summary>
    public async Task<SurveyFileContent> DownloadFileAsync(Guid id, Guid versionId, string subject, Guid fileId,
        CancellationToken ct = default)
    {
        RequireSubject(subject);
        var policy = filePolicy ?? throw new SurveyFileUnavailableException();
        await using var db = await factory.CreateDbContextAsync(ct);
        var allowed = AccessibleVersions(db, subject);
        var row = await OwnFiles(db, versionId, subject).AsNoTracking().SingleOrDefaultAsync(f =>
            f.Id == fileId && allowed.Any(v => v.SurveyId == id && v.Id == f.VersionId) &&
            (f.State == SurveyFileState.Bound || f.State == SurveyFileState.Available), ct)
            ?? throw new KeyNotFoundException();
        if (!row.Scanned && policy.RequireScan) throw new SurveyFileUnavailableException();
        byte[] bytes;
        try
        {
            await using var content = await policy.Storage.OpenReadAsync(row.Id, ct);
            bytes = await SurveyFilePolicy.ReadAsync(content, row.SizeBytes, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { throw new SurveyFileUnavailableException(); }
        if (bytes.Length != row.SizeBytes || !SHA256.HashData(bytes).SequenceEqual(row.Sha256))
            throw new SurveyFileUnavailableException();
        return new(row.OriginalFileName, row.ContentType, bytes);
    }

    /// <summary>Only unattached uploads can be deleted. Removal from answers happens through a revisioned save.</summary>
    public async Task DeleteFileAsync(Guid id, Guid versionId, string subject, Guid fileId,
        CancellationToken ct = default)
    {
        RequireSubject(subject);
        var policy = filePolicy ?? throw new SurveyFileUnavailableException();
        await using var db = await factory.CreateDbContextAsync(ct);
        var allowed = AccessibleVersions(db, subject);
        var row = await OwnFiles(db, versionId, subject).SingleOrDefaultAsync(f =>
            f.Id == fileId && allowed.Any(v => v.SurveyId == id && v.Id == f.VersionId), ct)
            ?? throw new KeyNotFoundException();
        if (row.State != SurveyFileState.Available)
            throw new SurveyConflictException("Only unattached uploads can be deleted.");
        await SurveyFileCleanup.RemoveAsync(db, row, policy.Storage, clock.GetUtcNow(), ct);
    }

    // Called inside the same serializable transaction as the validated draft or final submission.
    private async Task BindFilesAsync(SurveyDbContext db, Guid versionId, string subject, JsonElement schema,
        JsonElement answers, CancellationToken ct)
    {
        var fields = SurveyContract.FileFields(schema);
        if (fields.Count == 0) return;
        var rows = await OwnFiles(db, versionId, subject)
            .Where(f => f.State == SurveyFileState.Available || f.State == SurveyFileState.Bound)
            .ToDictionaryAsync(f => f.Id, ct);
        var retained = new HashSet<Guid>();
        foreach (var field in fields)
        {
            if (!answers.TryGetProperty(field.Key, out var value) || value.ValueKind == JsonValueKind.Null ||
                (value.ValueKind == JsonValueKind.String && value.GetString() == "")) continue;
            if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var fileId) ||
                !rows.TryGetValue(fileId, out var row) || row.QuestionKey != field.Key ||
                filePolicy == null || (!row.Scanned && filePolicy.RequireScan))
                throw new InvalidSurveyAnswersException([new(field.Key, "Belge bu soruya ait değil veya artık kullanılamıyor.")]);
            row.State = SurveyFileState.Bound;
            row.CollectAfterUtc = null;
            retained.Add(row.Id);
        }
        foreach (var obsolete in rows.Values.Where(f => f.State == SurveyFileState.Bound && !retained.Contains(f.Id)))
        {
            obsolete.State = SurveyFileState.Available;
            obsolete.CollectAfterUtc = clock.GetUtcNow().AddDays(1);
        }
    }
}

/// <summary>Deployment-wide scheduled cleanup. Never expose this as a respondent operation.</summary>
public sealed class SurveyFileCleanup(IDbContextFactory<SurveyDbContext> factory, SurveyFilePolicy policy,
    TimeProvider? clock = null)
{
    /// <summary>Claims at most 100 stale, unattached uploads per pass, with optimistic concurrency.</summary>
    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.Set<SurveyFileRow>().Where(f => f.CollectAfterUtc <= now && f.State != SurveyFileState.Bound)
            .OrderBy(f => f.CollectAfterUtc).Take(100).ToListAsync(ct);
        foreach (var row in rows)
        {
            try { await RemoveAsync(db, row, policy.Storage, now, ct); }
            catch (DbUpdateConcurrencyException) { db.Entry(row).State = EntityState.Detached; }
        }
    }

    internal static async Task RemoveAsync(SurveyDbContext db, SurveyFileRow row,
        ISurveyFileStorage storage, DateTimeOffset now, CancellationToken ct)
    {
        // First revoke access in the database. If deletion fails a later pass retries the same key.
        row.State = SurveyFileState.Deleting;
        row.CollectAfterUtc = now.AddMinutes(30);
        await db.SaveChangesAsync(ct);
        try { await storage.DeleteAsync(row.Id, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { throw new SurveyFileUnavailableException(); }
        db.Remove(row);
        await db.SaveChangesAsync(ct);
    }
}
