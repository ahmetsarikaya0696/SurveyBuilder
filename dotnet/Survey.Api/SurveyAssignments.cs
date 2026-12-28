using Microsoft.EntityFrameworkCore;
using Survey.Persistence;

namespace Survey.Api;

public static partial class SurveyEndpoints
{
    private static void MapAssignments(RouteGroupBuilder management, RouteGroupBuilder respondent)
    {
        var grants = management.MapGroup("/{id:guid}/versions/{versionId:guid}/assignments");
        grants.MapGet("/", async (Guid id, Guid versionId, int? skip, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).ListAssignmentsAsync(id, versionId, skip ?? 0, ct)));
        grants.MapPost("/", async (Guid id, Guid versionId, GrantRequest grant, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).AssignAsync(id, versionId, grant.UserId, grant.OrganizationId, grant.ExpiresAtUtc, ct)));
        grants.MapDelete("/{assignmentId:guid}", async (Guid id, Guid versionId, Guid assignmentId, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).RevokeAsync(id, versionId, assignmentId, ct)));
        respondent.MapGet("/", async (int? skip, int? take, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).GetAvailableSurveysAsync(skip ?? 0, take ?? 25, ct)));
        respondent.MapGet("/{id:guid}/versions/{versionId:guid}/mine", async (Guid id, Guid versionId, HttpContext context, IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
            Results.Ok(await Service(context, factory).GetMyResponseAsync(id, versionId, ct)));
    }

    public sealed record GrantRequest(string? UserId, string? OrganizationId, DateTimeOffset? ExpiresAtUtc);
}
