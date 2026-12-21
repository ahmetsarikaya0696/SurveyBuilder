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
    bool HasPermission(string permission);
}

internal static class SurveyAccess
{
    internal static bool Allows(this ISurveyUserContext user, string permission)
    {
        if (!user.HasPermission(permission)) return false;
        if (permission == "survey.platform") return true;
        if (user.ApplicationId == Guid.Empty) return false;
        return permission != "survey.respond" ||
            user.UserId is { Length: > 0 and <= 200 } id && id == id.Trim();
    }
}

internal sealed class ClaimsSurveyUserContext : ISurveyUserContext
{
    private readonly ClaimsPrincipal principal;
    public Guid ApplicationId { get; }
    public string? UserId { get; }

    public ClaimsSurveyUserContext(IHttpContextAccessor accessor)
    {
        principal = accessor.HttpContext?.User ?? throw new InvalidOperationException("Missing HTTP context.");
        if (principal.FindAll("application_id").ToArray() is [var app] && Guid.TryParse(app.Value, out var id))
            ApplicationId = id;
        if (principal.FindAll("sub").ToArray() is [var subject]) UserId = subject.Value;
    }

    public bool HasPermission(string permission) => principal.HasClaim("permission", permission);
}
