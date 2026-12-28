using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Persistence;

/// <summary>Relational survey storage. Configure SQL Server in the host; use migrations in production.</summary>
public sealed class SurveyDbContext(DbContextOptions<SurveyDbContext> options) : DbContext(options)
{
    internal DbSet<ApplicationRow> Applications => Set<ApplicationRow>();
    internal DbSet<AssignmentRow> Assignments => Set<AssignmentRow>();
    internal DbSet<SurveyRow> Surveys => Set<SurveyRow>();
    internal DbSet<VersionRow> Versions => Set<VersionRow>();
    internal DbSet<ResponseDraftRow> Drafts => Set<ResponseDraftRow>();
    internal DbSet<ResponseRow> Responses => Set<ResponseRow>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        AssignmentRow.Configure(modelBuilder, Database.IsSqlServer());
        SurveyFileRow.Configure(modelBuilder, Database.IsSqlServer());
        var application = modelBuilder.Entity<ApplicationRow>();
        application.ToTable("SurveyApplications");
        application.HasKey(x => x.Id);
        application.Property(x => x.Id).ValueGeneratedNever();
        application.Property(x => x.Code).HasMaxLength(64).IsRequired();
        application.Property(x => x.Name).HasMaxLength(200).IsRequired();
        application.HasIndex(x => x.Code).IsUnique();

        var survey = modelBuilder.Entity<SurveyRow>();
        survey.ToTable("Surveys");
        survey.HasKey(x => x.Id);
        survey.Property(x => x.Id).ValueGeneratedNever();
        survey.Property(x => x.Revision).IsConcurrencyToken();
        survey.Property(x => x.TenantId).HasMaxLength(200);
        survey.HasIndex(x => new { x.ApplicationId, x.TenantId });
        if (Database.IsSqlServer()) survey.Property(x => x.TenantId).UseCollation("Latin1_General_100_BIN2");
        survey.HasOne<ApplicationRow>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        survey.HasMany(x => x.Versions).WithOne().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Restrict);

        var version = modelBuilder.Entity<VersionRow>();
        version.ToTable("SurveyVersions");
        version.HasKey(x => x.Id);
        version.Property(x => x.Id).ValueGeneratedNever();
        version.HasIndex(x => new { x.SurveyId, x.Number }).IsUnique();
        version.Property(x => x.Title).HasMaxLength(200).IsRequired();
        version.Property(x => x.SchemaJson).IsRequired();

        var draft = modelBuilder.Entity<ResponseDraftRow>();
        draft.ToTable("SurveyResponseDrafts");
        draft.HasKey(x => new { x.VersionId, x.SubjectId });
        draft.Property(x => x.SubjectId).HasMaxLength(200);
        if (Database.IsSqlServer()) draft.Property(x => x.SubjectId).UseCollation("Latin1_General_100_BIN2");
        draft.Property(x => x.OrganizationId).HasMaxLength(200);
        if (Database.IsSqlServer()) draft.Property(x => x.OrganizationId).UseCollation("Latin1_General_100_BIN2");
        draft.Property(x => x.Revision).IsConcurrencyToken();
        draft.HasOne<VersionRow>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);

        var response = modelBuilder.Entity<ResponseRow>();
        response.ToTable("SurveyResponses");
        response.HasKey(x => x.Id);
        response.Property(x => x.Id).ValueGeneratedNever();
        response.Property(x => x.SubjectId).HasMaxLength(200).IsRequired();
        if (Database.IsSqlServer())
            response.Property(x => x.SubjectId).UseCollation("Latin1_General_100_BIN2");
        response.Property(x => x.OrganizationId).HasMaxLength(200);
        if (Database.IsSqlServer()) response.Property(x => x.OrganizationId).UseCollation("Latin1_General_100_BIN2");
        response.Property(x => x.AnswersJson).IsRequired();
        response.HasIndex(x => new { x.VersionId, x.SubjectId }).IsUnique();
        response.HasOne<VersionRow>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SurveyRow
{
    public string? TenantId { get; init; }
    public Guid ApplicationId { get; set; }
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
    public string? RuleSource { get; set; }
    public byte[]? RuleAssembly { get; set; }
    public string SchemaJson { get; set; } = "";
    public SurveyVersionStatus Status { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}

internal sealed class ResponseRow
{
    public Guid Id { get; set; }
    public Guid VersionId { get; set; }
    public string? OrganizationId { get; init; }
    public string SubjectId { get; set; } = "";
    public string AnswersJson { get; set; } = "";
    public DateTimeOffset SubmittedAt { get; set; }
}

internal sealed class ApplicationRow
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsEnabled { get; set; }
}

internal sealed class ResponseDraftRow
{
    public Guid VersionId { get; set; }
    public string? OrganizationId { get; init; }
    public string SubjectId { get; set; } = "";
    public Guid Revision { get; set; }
    public string NextKey { get; set; } = "";
    public string AnswersJson { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
}
