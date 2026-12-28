using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

/// <summary>One grant on a specific immutable version. Exactly one target is required.</summary>
public sealed record SurveyAssignment(Guid Id, string? UserId, string? OrganizationId, DateTimeOffset? ExpiresAtUtc);

internal sealed class AssignmentRow
{
    public Guid Id { get; init; }
    public Guid VersionId { get; init; }
    public string? UserId { get; init; }
    public string? OrganizationId { get; init; }
    public required string AssignedBy { get; init; }
    public DateTimeOffset AssignedAtUtc { get; init; }
    public long? ExpiresUtcTicks { get; init; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public string? RevokedBy { get; set; }

    internal static void Configure(ModelBuilder model, bool sqlServer)
    {
        var entity = model.Entity<AssignmentRow>();
        entity.ToTable("SurveyAssignments", t => t.HasCheckConstraint("CK_SurveyAssignments_OneTarget",
            "([UserId] IS NULL AND [OrganizationId] IS NOT NULL) OR ([UserId] IS NOT NULL AND [OrganizationId] IS NULL)"));
        entity.HasKey(a => a.Id);
        entity.Property(a => a.Id).ValueGeneratedNever();
        entity.HasOne<VersionRow>().WithMany().HasForeignKey(a => a.VersionId).OnDelete(DeleteBehavior.Restrict);
        entity.Property(a => a.AssignedBy).HasMaxLength(200);
        entity.Property(a => a.RevokedBy).HasMaxLength(200);
        entity.Property(a => a.RevokedAtUtc).IsConcurrencyToken();
        foreach (var target in new[] { nameof(UserId), nameof(OrganizationId) })
        {
            var column = entity.Property<string?>(target).HasMaxLength(200);
            if (sqlServer) column.UseCollation("Latin1_General_100_BIN2");
            entity.HasIndex(nameof(VersionId), target).IsUnique()
                .HasFilter($"[{target}] IS NOT NULL AND [RevokedAtUtc] IS NULL");
        }
        entity.HasIndex(a => a.VersionId);
    }

    internal SurveyAssignment Snapshot() => new(Id, UserId, OrganizationId,
        ExpiresUtcTicks is long ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null);
}

public sealed partial class SurveyService
{
    // Tenant ownership is inherited through the version FK. Null tenant never means "all".
    private IQueryable<VersionRow> AccessibleVersions(SurveyDbContext db, string? subject)
    {
        if (scope.UserId != null && scope.UserId != subject) throw new KeyNotFoundException();
        var now = clock.GetUtcNow().UtcTicks;
        var legacy = scope.AllowUnassigned && scope.TenantId == null;
        return db.Surveys.Where(s => s.ApplicationId == scope.ApplicationId && s.TenantId == scope.TenantId &&
                db.Applications.Any(a => a.Id == s.ApplicationId && a.IsEnabled))
            .SelectMany(s => s.Versions)
            .Where(v => (legacy && !db.Assignments.Any(a => a.VersionId == v.Id)) ||
                (subject != null && db.Assignments.Any(a => a.VersionId == v.Id && a.RevokedAtUtc == null &&
                    (a.ExpiresUtcTicks == null || a.ExpiresUtcTicks > now) &&
                    (a.UserId == subject || (scope.OrganizationId != null && a.OrganizationId == scope.OrganizationId)))));
    }

    private async Task RequireRespondentAsync(SurveyDbContext db, Guid id, Guid versionId, string subject, CancellationToken ct)
    {
        RequireSubject(subject);
        if (!await AccessibleVersions(db, subject).AnyAsync(v => v.SurveyId == id && v.Id == versionId, ct))
            throw new KeyNotFoundException();
    }

    /// <summary>Returns the published versions visible to this authenticated respondent.</summary>
    public async Task<IReadOnlyList<SurveySummary>> GetAvailableSurveysAsync(int skip = 0, int take = 25, CancellationToken ct = default)
    {
        if (skip < 0 || take is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(take));
        RequireSubject(scope.UserId!);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await AccessibleVersions(db, scope.UserId).Where(v => v.Status == SurveyVersionStatus.Published)
            .OrderBy(v => v.SurveyId).Skip(skip).Take(take).Select(v => new SurveySummary(v.SurveyId, v.Title)).ToListAsync(ct);
    }

    /// <summary>Read the actor's own response, including after closing, while the assignment is valid.</summary>
    public async Task<SurveyResponse> GetMyResponseAsync(Guid id, Guid versionId, CancellationToken ct = default)
    {
        RequireSubject(scope.UserId!);
        await using var db = await factory.CreateDbContextAsync(ct);
        var allowed = AccessibleVersions(db, scope.UserId);
        var result = await (from v in allowed
                            join r in db.Responses.AsNoTracking() on v.Id equals r.VersionId
                            where v.Id == versionId && v.SurveyId == id && r.SubjectId == scope.UserId &&
                                r.OrganizationId == scope.OrganizationId
                            select new { Row = r, v.Title, v.SchemaJson }).SingleOrDefaultAsync(ct)
                     ?? throw new KeyNotFoundException();
        var row = result.Row;
        return new(row.Id, row.SubjectId, row.SubmittedAt, Parse(row.AnswersJson))
            { Title = result.Title, Schema = Parse(result.SchemaJson) };
    }

    /// <summary>Assign a version to a user or organization, preserving revoked grants for audit.</summary>
    public async Task<SurveyAssignment> AssignAsync(Guid id, Guid versionId, string? userId, string? organizationId,
        DateTimeOffset? expiresAtUtc, CancellationToken ct = default)
    {
        RequireSubject(scope.UserId!);
        var now = clock.GetUtcNow();
        if ((userId == null) == (organizationId == null) || !ApplicationScope.ValidId(userId ?? organizationId) ||
            expiresAtUtc <= now) throw new ArgumentException("Provide one valid target and an optional future expiry.");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await ScopedSurvey(db, id).AnyAsync(s => s.Versions.Any(v => v.Id == versionId), ct))
            throw new KeyNotFoundException();
        var prior = await db.Assignments.SingleOrDefaultAsync(a => a.VersionId == versionId && a.RevokedAtUtc == null &&
            a.UserId == userId && a.OrganizationId == organizationId, ct);
        if (prior != null)
        {
            if (prior.ExpiresUtcTicks == null || prior.ExpiresUtcTicks > now.UtcTicks)
                throw new SurveyConflictException("Target already assigned.");
            prior.RevokedAtUtc = now;
            prior.RevokedBy = scope.UserId;
            // Release the filtered unique key before inserting the renewal. Roll back both on failure.
            await db.SaveChangesAsync(ct);
        }
        var row = new AssignmentRow
        {
            Id = Guid.NewGuid(), VersionId = versionId, UserId = userId, OrganizationId = organizationId,
            AssignedBy = scope.UserId!, AssignedAtUtc = now, ExpiresUtcTicks = expiresAtUtc?.UtcTicks
        };
        db.Assignments.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return row.Snapshot();
    }

    private IQueryable<AssignmentRow> Grants(SurveyDbContext db, Guid id, Guid versionId)
    {
        var surveys = ScopedSurvey(db, id);
        return db.Assignments.Where(a => a.VersionId == versionId && a.RevokedAtUtc == null &&
            surveys.Any(s => s.Versions.Any(v => v.Id == a.VersionId)));
    }

    /// <summary>Lists grants for the selected version. Expired grants remain visible until revoked.</summary>
    public async Task<SurveyAssignment[]> ListAssignmentsAsync(Guid id, Guid versionId, int skip = 0, CancellationToken ct = default)
    {
        if (skip < 0) throw new ArgumentOutOfRangeException(nameof(skip));
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await ScopedSurvey(db, id).AnyAsync(s => s.Versions.Any(v => v.Id == versionId), ct))
            throw new KeyNotFoundException();
        var rows = await Grants(db, id, versionId).OrderBy(a => a.Id).Skip(skip).Take(25).ToArrayAsync(ct);
        return rows.Select(r => r.Snapshot()).ToArray();
    }

    /// <summary>Revocation does not return a version to implicit legacy access.</summary>
    public async Task<SurveyAssignment> RevokeAsync(Guid id, Guid versionId, Guid assignmentId, CancellationToken ct = default)
    {
        RequireSubject(scope.UserId!);
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await Grants(db, id, versionId).SingleOrDefaultAsync(a => a.Id == assignmentId, ct)
            ?? throw new KeyNotFoundException();
        row.RevokedAtUtc = clock.GetUtcNow();
        row.RevokedBy = scope.UserId;
        await db.SaveChangesAsync(ct);
        return row.Snapshot();
    }
}
