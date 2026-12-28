using Microsoft.EntityFrameworkCore;

namespace Survey.Persistence;

internal enum SurveyFileState { Staging, Available, Bound, Deleting }

internal sealed class SurveyFileRow
{
    public Guid Id { get; init; }
    public Guid VersionId { get; init; }
    public required string SubjectId { get; init; }
    public string? OrganizationId { get; init; }
    public required string QuestionKey { get; init; }
    public required string OriginalFileName { get; init; }
    public required string ContentType { get; init; }
    public int SizeBytes { get; init; }
    public required byte[] Sha256 { get; init; }
    public bool Scanned { get; init; }
    public DateTimeOffset UploadedAtUtc { get; init; }
    public SurveyFileState State { get; set; }
    public DateTimeOffset? CollectAfterUtc { get; set; }

    internal static void Configure(ModelBuilder modelBuilder, bool sqlServer)
    {
        var file = modelBuilder.Entity<SurveyFileRow>();
        file.ToTable("SurveyFiles");
        file.HasKey(f => f.Id);
        file.Property(f => f.Id).ValueGeneratedNever();
        file.HasOne<VersionRow>().WithMany().HasForeignKey(f => f.VersionId).OnDelete(DeleteBehavior.Restrict);
        file.Property(f => f.SubjectId).HasMaxLength(200);
        if (sqlServer) file.Property(f => f.SubjectId).UseCollation("Latin1_General_100_BIN2");
        file.Property(f => f.OrganizationId).HasMaxLength(200);
        if (sqlServer) file.Property(f => f.OrganizationId).UseCollation("Latin1_General_100_BIN2");
        file.Property(f => f.QuestionKey).HasMaxLength(200);
        file.Property(f => f.OriginalFileName).HasMaxLength(200);
        file.Property(f => f.ContentType).HasMaxLength(64);
        file.Property(f => f.Sha256).HasMaxLength(32);
        file.Property(f => f.State).IsConcurrencyToken();
        file.Property(f => f.CollectAfterUtc)
            .HasConversion(value => value!.Value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero))
            .IsConcurrencyToken();
        file.HasIndex(f => new { f.VersionId, f.SubjectId });
        file.HasIndex(f => f.CollectAfterUtc);
    }
}
