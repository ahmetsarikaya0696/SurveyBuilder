using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Survey.Persistence;

namespace Survey.Api;

public static class SurveyApiHost
{
    public static WebApplication Create(string[] args, Action<WebApplicationBuilder> configureHost)
    {
        var builder = WebApplication.CreateBuilder(args);
        configureHost(builder);
        builder.Services.AddDbContextFactory<SurveyDbContext>(options => options.UseSqlServer(
            builder.Configuration.GetConnectionString("Survey") ?? throw new InvalidOperationException("ConnectionStrings:Survey is required.")));
        builder.Services.AddSurveyApi();
        if (builder.Configuration["Survey:Files:Directory"] is { Length: > 0 } directory)
            builder.Services.AddSurveyFiles(directory, builder.Configuration.GetValue("Survey:Files:RequireScan", true));
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<SurveyHttpBoundary>();
        app.MapSurveyApi();
        return app;
    }
}

/// <summary>Use only server-verified identities. Register scoped, with stable values per request.</summary>
public interface ISurveyUserContext
{
    Guid ApplicationId { get; }
    string? UserId { get; }
    string? TenantId => null;
    string? OrganizationId => null;
    bool HasPermission(string permission);
}

public static class SurveyAccess
{
    public static ApplicationScope Scope(this ISurveyUserContext user, IConfiguration configuration, Guid? platformApplication = null) =>
        new(platformApplication ?? user.ApplicationId, user.TenantId, user.OrganizationId, user.UserId)
        {
            AllowUnassigned = configuration.GetValue<bool>("Survey:AllowUnassigned")
        };

    public static bool ReadOptionalId(this ClaimsIdentity identity, string type, out string? value)
    {
        var claims = identity.FindAll(type).ToArray();
        value = claims.Length == 1 ? claims[0].Value : null;
        return claims.Length == 0 || ApplicationScope.ValidId(value);
    }

    internal static bool Allows(this ISurveyUserContext user, string permission)
    {
        if (!user.HasPermission(permission) ||
            (user.TenantId != null && !ApplicationScope.ValidId(user.TenantId)) ||
            (user.OrganizationId != null && !ApplicationScope.ValidId(user.OrganizationId)) ||
            (user.UserId != null && !ApplicationScope.ValidId(user.UserId))) return false;
        if (permission == "survey.platform") return true;
        if (user.ApplicationId == Guid.Empty) return false;
        return permission != "survey.respond" ||
            user.UserId is { Length: > 0 and <= 200 } id && id == id.Trim();
    }
}

internal sealed class ClaimsSurveyUserContext : ISurveyUserContext
{
    private readonly ClaimsIdentity? principal;
    public string? TenantId { get; }
    public string? OrganizationId { get; }
    public Guid ApplicationId { get; }
    public string? UserId { get; }

    public ClaimsSurveyUserContext(IHttpContextAccessor accessor)
    {
        if (accessor.HttpContext?.User.Identities.Where(i => i.IsAuthenticated).ToArray() is not [var identity] ||
            !identity.ReadOptionalId("tenant_id", out var tenant) ||
            !identity.ReadOptionalId("organization_id", out var org) ||
            !identity.ReadOptionalId("sub", out var subject)) return;
        principal = identity;
        if (identity.FindAll("application_id").ToArray() is [var app] && Guid.TryParse(app.Value, out var id))
            ApplicationId = id;
        (TenantId, OrganizationId, UserId) = (tenant, org, subject);
    }

    public bool HasPermission(string permission) => principal?.HasClaim("permission", permission) == true;
}
