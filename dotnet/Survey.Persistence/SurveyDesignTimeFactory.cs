using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Survey.Persistence;

/// <summary>Builds the SQL Server model for migration tooling without embedding production credentials.</summary>
public sealed class SurveyDesignTimeFactory : IDesignTimeDbContextFactory<SurveyDbContext>
{
    /// <inheritdoc />
    public SurveyDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("SURVEY_SQL_CONNECTION")
            ?? "Server=localhost;Database=SurveyBuilder;Integrated Security=true;TrustServerCertificate=true";
        return new SurveyDbContext(new DbContextOptionsBuilder<SurveyDbContext>().UseSqlServer(connection).Options);
    }
}
