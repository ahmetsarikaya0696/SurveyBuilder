using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Survey.Persistence;
using Survey.Core;
using Survey.Api.Validation;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Survey.Api;

/// <summary>Central API integration. Application and subject identities are derived exclusively from validated claims.</summary>
public static class SurveyEndpoints
{
    /// <summary>Registers policies without changing the host's authentication scheme.</summary>
    public static IServiceCollection AddSurveyApi(this IServiceCollection services)
    {
        // Custom C# source is untrusted: keep the container runner as the production default.
        // Local process execution is opt-in and restricted to Development only.
        services.TryAddSingleton<IRuleRunner>(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var environment = provider.GetRequiredService<IHostEnvironment>();
            var mode = configuration["Survey:RuleRunner"] ?? "Container";
            return mode switch
            {
                "Container" => new ContainerRuleRunner(),
                "Disabled" => new DisabledRuleRunner(),
                "Bubblewrap" => ActivatorUtilities.CreateInstance<BubblewrapRuleRunner>(provider),
                "LocalDevelopment" when environment.IsDevelopment() =>
                    ActivatorUtilities.CreateInstance<LocalDevelopmentRuleRunner>(provider),
                "LocalDevelopment" => throw new InvalidOperationException(
                    "LocalDevelopment rule execution is forbidden outside Development."),
                _ => throw new InvalidOperationException("Unsupported Survey:RuleRunner configuration.")
            };
        });
        services.AddAuthorization(options =>
        {
            options.AddPolicy("SurveyPlatformAdmin", p => p.RequireAuthenticatedUser().RequireClaim("permission", "survey.platform"));
            options.AddPolicy("SurveyRuleDeveloper", p => p.RequireAuthenticatedUser().RequireClaim("permission", "survey.rules").RequireAssertion(c => HasScope(c.User)));
            options.AddPolicy("SurveyManager", p => p.RequireAuthenticatedUser().RequireClaim("permission", "survey.manage").RequireAssertion(c => HasScope(c.User)));
            options.AddPolicy("SurveyRespondent", p => p.RequireAuthenticatedUser().RequireClaim("permission", "survey.respond").RequireAssertion(c => HasScope(c.User) && ValidSubject(c.User)));
        });
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.MaxDepth = 30);
        return services;
    }

    /// <summary>Maps bearer-token endpoints. Cookie-based hosts should proxy through their own antiforgery-protected BFF.</summary>
    public static void MapSurveyApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
        endpoints.MapGet("/health/ready", async (IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                return await db.Database.CanConnectAsync(ct) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any()
                    ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(503); }
        }).AllowAnonymous();
        endpoints.MapPost("/api/applications", async (RegisterApplication request, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await new ApplicationRegistry(factory).RegisterAsync(request.Code, request.Name, ct)))
            .RequireAuthorization("SurveyPlatformAdmin");

        var platform = endpoints.MapGroup("/api/platform/applications").RequireAuthorization("SurveyPlatformAdmin");
        platform.MapGet("/", async (int? skip, int? take, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await new ApplicationRegistry(factory).ListAsync(skip ?? 0, take ?? 25, ct)));
        platform.MapGet("/{applicationId:guid}/surveys", async (Guid applicationId, int? skip, int? take, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await new SurveyService(factory, new(applicationId)).ListAsync(skip ?? 0, take ?? 25, ct)));
        platform.MapGet("/{applicationId:guid}/surveys/{id:guid}", async (Guid applicationId, Guid id, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await new SurveyService(factory, new(applicationId)).GetAsync(id, ct)));
        platform.MapGet("/{applicationId:guid}/surveys/{id:guid}/versions/{versionId:guid}/statistics", async (Guid applicationId, Guid id, Guid versionId, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await new SurveyReporting(factory, new(applicationId)).GetStatisticsAsync(id, versionId, ct)));
        platform.MapGet("/{applicationId:guid}/surveys/{id:guid}/versions/{versionId:guid}/responses", async (Guid applicationId, Guid id, Guid versionId, int? skip, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await new SurveyReporting(factory, new(applicationId)).GetResponsesAsync(id, versionId, skip ?? 0, 10, ct)));

        var developer = endpoints.MapGroup("/api/developer/surveys").RequireAuthorization("SurveyRuleDeveloper");
        developer.MapGet("/", async (int? skip, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).ListAsync(skip ?? 0, 25, ct)));
        developer.MapGet("/{id:guid}/versions", async (Guid id, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
        {
            var survey = await Service(context, factory).GetAsync(id, ct);
            return Results.Ok(survey.Versions.Select(v => new RuleVersion(v.Id, v.Number, v.Title, v.Status == SurveyVersionStatus.Draft)));
        });
        var rules = endpoints.MapGroup("/api/developer/surveys/{id:guid}/versions/{versionId:guid}/rules")
            .RequireAuthorization("SurveyRuleDeveloper");
        rules.MapGet("/", async (Guid id, Guid versionId, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).GetRulesAsync(id, versionId, ct)));
        rules.MapPost("/check", async (Guid id, Guid versionId, RuleEdit edit, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).ReviewRulesAsync(id, versionId, edit, false, ct)));
        rules.MapPut("/", async (Guid id, Guid versionId, RuleEdit edit, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).ReviewRulesAsync(id, versionId, edit, true, ct)));

        var management = endpoints.MapGroup("/api/management/surveys").RequireAuthorization("SurveyManager");
        management.MapGet("/", async (int? skip, int? take, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).ListAsync(skip ?? 0, take ?? 25, ct)));
        management.MapPost("/", async (CreateSurvey request, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).CreateAsync(request.Title, request.Schema, ct)));
        management.MapGet("/{id:guid}", async (Guid id, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).GetAsync(id, ct)));
        management.MapPut("/{id:guid}/versions/{versionId:guid}", async (Guid id, Guid versionId, EditSurvey request, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).EditDraftAsync(id, request.Revision, versionId, request.Title, request.Schema, ct)));
        management.MapPost("/{id:guid}/versions", async (Guid id, RevisionRequest request, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).StartRevisionAsync(id, request.Revision, ct)));
        management.MapPost("/{id:guid}/versions/{versionId:guid}/publish", async (Guid id, Guid versionId, RevisionRequest request, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).PublishAsync(id, request.Revision, versionId, ct)));
        management.MapPost("/{id:guid}/versions/{versionId:guid}/close", async (Guid id, Guid versionId, RevisionRequest request, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).CloseAsync(id, request.Revision, versionId, ct)));

        management.MapGet("/{id:guid}/versions/{versionId:guid}/statistics", async (Guid id, Guid versionId, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Reports(context, factory).GetStatisticsAsync(id, versionId, ct)));
        management.MapGet("/{id:guid}/versions/{versionId:guid}/responses", async (Guid id, Guid versionId, int? skip, int? take, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Reports(context, factory).GetResponsesAsync(id, versionId, skip ?? 0, take ?? 10, ct)));
        management.MapGet("/{id:guid}/versions/{versionId:guid}/responses.csv", async (Guid id, Guid versionId, int? skip, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.File(System.Text.Encoding.UTF8.GetBytes(SurveyReporting.ToCsv(await Reports(context, factory).GetResponsesAsync(id, versionId, skip ?? 0, 10, ct))), "text/csv; charset=utf-8", $"survey-{id}-{versionId}.csv"));

        var respondent = endpoints.MapGroup("/api/surveys").RequireAuthorization("SurveyRespondent");
        respondent.MapGet("/{id:guid}", async (Guid id, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).GetPublishedAsync(id, ct)));
        respondent.MapPost("/{id:guid}/versions/{versionId:guid}/responses", async (Guid id, Guid versionId, SubmitResponse request, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).SubmitAsync(id, versionId, context.User.FindFirstValue("sub")!, request.Answers, ct)));
    }

    private static SurveyReporting Reports(HttpContext context, IDbContextFactory<SurveyDbContext> factory) =>
        new(factory, new(Guid.Parse(context.User.FindFirstValue("application_id")!)));

    private static SurveyService Service(HttpContext context, IDbContextFactory<SurveyDbContext> factory) =>
        new(factory, new(Guid.Parse(context.User.FindFirstValue("application_id")!)), ruleRunner: context.RequestServices.GetRequiredService<IRuleRunner>());

    private static bool HasScope(ClaimsPrincipal principal) => principal.FindAll("application_id").Count() == 1 &&
        Guid.TryParse(principal.FindFirstValue("application_id"), out var id) && id != Guid.Empty;

    private static bool ValidSubject(ClaimsPrincipal principal)
    {
        var subjects = principal.FindAll("sub").ToArray();
        return subjects.Length == 1 && !string.IsNullOrWhiteSpace(subjects[0].Value) &&
            subjects[0].Value.Length <= 200 && subjects[0].Value == subjects[0].Value.Trim();
    }
}

public sealed record RegisterApplication(string Code, string Name);
public sealed record CreateSurvey(string Title, JsonElement Schema);
public sealed record EditSurvey(Guid Revision, string Title, JsonElement Schema);
public sealed record RevisionRequest(Guid Revision);
public sealed record SubmitResponse(JsonElement Answers);
