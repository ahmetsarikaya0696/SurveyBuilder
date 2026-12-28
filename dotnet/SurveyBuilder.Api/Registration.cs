using Microsoft.EntityFrameworkCore;
using Survey.Persistence;

namespace Survey.Api;

public static class SurveyRegistration
{
    public static IServiceCollection AddSurveyApi(this IServiceCollection services, IConfiguration configuration)
    {
        var connection = configuration.GetConnectionString("Survey");
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("ConnectionStrings:Survey is required.");
        services.AddDbContextFactory<SurveyDbContext>(options => options.UseSqlServer(connection));
        if (configuration["Survey:Files:Directory"] is { Length: > 0 } directory)
            services.AddSurveyFiles(directory, configuration.GetValue("Survey:Files:RequireScan", true));
        return services.AddSurveyApi();
    }

    public static async Task MigrateSurveyAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SurveyDbContext>>();
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.MigrateAsync(ct);
    }
}
