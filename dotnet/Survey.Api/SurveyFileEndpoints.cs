using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Survey.Persistence;

namespace Survey.Api;

internal sealed class SurveyFileUploadEndpoint;

public static partial class SurveyEndpoints
{
    /// <summary>
    /// Enables private storage and periodic cleanup. Register ISurveyFileScanner for mandatory scanning.
    /// A custom ISurveyFileStorage may be registered before this method to replace local disk.
    /// </summary>
    public static IServiceCollection AddSurveyFiles(this IServiceCollection services, string directory, bool requireScan = true)
    {
        services.TryAddSingleton<ISurveyFileStorage>(provider =>
        {
            var webRoot = provider.GetService<IWebHostEnvironment>()?.WebRootPath;
            if (!string.IsNullOrWhiteSpace(webRoot))
            {
                var relative = Path.GetRelativePath(webRoot, directory);
                if (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !Path.IsPathFullyQualified(relative))
                    throw new InvalidOperationException("Configure private survey storage outside the web root.");
            }
            return new LocalSurveyFileStorage(directory);
        });
        services.TryAddScoped(provider => new SurveyFilePolicy(provider.GetRequiredService<ISurveyFileStorage>(),
            provider.GetService<ISurveyFileScanner>(), provider.GetService<ISurveyFileValidator>(), requireScan));
        services.TryAddScoped<SurveyFileCleanup>();
        services.AddHostedService<SurveyFileCleanupWorker>();
        return services;
    }

    private static void MapFiles(RouteGroupBuilder respondent)
    {
        const string path = "/{id:guid}/versions/{versionId:guid}/files";
        respondent.MapPost(path + "/{questionKey}", async (Guid id, Guid versionId, string questionKey, HttpContext context,
            IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
        {
            if (context.Request.ContentType != "application/octet-stream" ||
                !context.Request.Headers.TryGetValue("X-Survey-File-Name", out var name) ||
                name.Count != 1 || name[0] is not { Length: > 0 and <= 2400 } encoded)
                return Results.BadRequest();
            var fileId = await Service(context, factory).UploadFileAsync(id, versionId, Current(context).UserId!,
                questionKey, Uri.UnescapeDataString(encoded), context.Request.Body, ct);
            return Results.Text(fileId.ToString("D"));
        }).WithMetadata(new SurveyFileUploadEndpoint());

        respondent.MapGet(path + "/{fileId:guid}", async (Guid id, Guid versionId, Guid fileId, HttpContext context,
            IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
        {
            var result = await Service(context, factory).DownloadFileAsync(id, versionId, Current(context).UserId!,
                fileId, ct);
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(result.Content, result.ContentType, result.Name);
        });

        respondent.MapDelete(path + "/{fileId:guid}", async (Guid id, Guid versionId, Guid fileId, HttpContext context,
            IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
        {
            await Service(context, factory).DeleteFileAsync(id, versionId, Current(context).UserId!, fileId, ct);
            return Results.NoContent();
        });
    }
}

internal sealed class SurveyFileCleanupWorker(IServiceScopeFactory scopes, ILogger<SurveyFileCleanupWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SurveyFileCleanup>().RunAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Survey attachment cleanup failed ({ErrorType}).", error.GetType().Name);
            }
        }
    }
}
