using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

/// <summary>Relational survey storage. Configure SQL Server in the host; use migrations in production.</summary>
public sealed class SurveyDbContext(DbContextOptions<SurveyDbContext> options) : DbContext(options)
{
    internal DbSet<SurveyRow> Surveys => Set<SurveyRow>();
    internal DbSet<VersionRow> Versions => Set<VersionRow>();
    internal DbSet<ResponseRow> Responses => Set<ResponseRow>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var survey = modelBuilder.Entity<SurveyRow>();
        survey.ToTable("Surveys");
        survey.HasKey(x => x.Id);
        survey.Property(x => x.Id).ValueGeneratedNever();
        survey.Property(x => x.Revision).IsConcurrencyToken();
        survey.HasMany(x => x.Versions).WithOne().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Restrict);

        var version = modelBuilder.Entity<VersionRow>();
        version.ToTable("SurveyVersions");
        version.HasKey(x => x.Id);
        version.Property(x => x.Id).ValueGeneratedNever();
        version.HasIndex(x => new { x.SurveyId, x.Number }).IsUnique();
        version.Property(x => x.Title).HasMaxLength(200).IsRequired();
        version.Property(x => x.SchemaJson).IsRequired();

        var response = modelBuilder.Entity<ResponseRow>();
        response.ToTable("SurveyResponses");
        response.HasKey(x => x.Id);
        response.Property(x => x.Id).ValueGeneratedNever();
        response.Property(x => x.SubjectId).HasMaxLength(200).IsRequired();
        if (Database.IsSqlServer())
            response.Property(x => x.SubjectId).UseCollation("Latin1_General_100_BIN2");
        response.Property(x => x.AnswersJson).IsRequired();
        response.HasIndex(x => new { x.VersionId, x.SubjectId }).IsUnique();
        response.HasOne<VersionRow>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SurveyRow
{
    public Guid Id { get; set; }
    public Guid Revision { get; set; }
    public List<VersionRow> Versions { get; set; } = [];
}

internal sealed class VersionRow
{
    public Guid Id { get; set; }
    public Guid SurveyId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string SchemaJson { get; set; } = "";
    public SurveyVersionStatus Status { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}

internal sealed class ResponseRow
{
    public Guid Id { get; set; }
    public Guid VersionId { get; set; }
    public string SubjectId { get; set; } = "";
    public string AnswersJson { get; set; } = "";
    public DateTimeOffset SubmittedAt { get; set; }
}
