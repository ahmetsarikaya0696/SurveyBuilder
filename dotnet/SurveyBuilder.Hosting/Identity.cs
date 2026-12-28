using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Survey.Api;
using Survey.Persistence;
using SurveyBuilder.Client;
using System.Net;
using System.Security.Claims;

namespace SurveyBuilder.Hosting;

internal sealed class IdentityContext : ISurveyUserContext
{
    public Guid ApplicationId { get; }
    public string? UserId { get; }
    public string? TenantId { get; }
    public string? OrganizationId { get; }
    private readonly ClaimsIdentity? identity;
    private readonly IReadOnlyDictionary<string,string> roles;
    public IdentityContext(IHttpContextAccessor accessor, IOptions<IdentityOptions> identityOptions,
        IOptions<SurveyHostingOptions> options)
    {
        roles = options.Value.PermissionRoles;
        var claims = identityOptions.Value.ClaimsIdentity;
        var type = options.Value.UserIdClaim ?? claims.UserIdClaimType;
        var principal = accessor.HttpContext?.User;
        if (principal?.Identities.Where(i => i.IsAuthenticated).ToArray() is not [var authenticated]) return;
        if (authenticated.FindAll(type).ToArray() is not [var subject] ||
            string.IsNullOrWhiteSpace(subject.Value) || subject.Value.Length > 200 ||
            subject.Value != subject.Value.Trim()) return;
        var app = options.Value.ApplicationId;
        var scopes = authenticated.FindAll("application_id").ToArray();
        if (app == Guid.Empty || scopes.Length > 1 ||
            (scopes.Length == 1 && (!Guid.TryParse(scopes[0].Value, out var scoped) || app != scoped))) return;
        if (!authenticated.ReadOptionalId(options.Value.TenantIdClaim, out var tenant) ||
            !authenticated.ReadOptionalId(options.Value.OrganizationIdClaim, out var organization)) return;
        (TenantId, OrganizationId) = (tenant, organization);
        identity = authenticated;
        UserId = subject.Value;
        ApplicationId = app;
    }

    public bool HasPermission(string permission) => identity is not null &&
        (identity.HasClaim("permission", permission) ||
         (roles.TryGetValue(permission, out var role) && identity.HasClaim(identity.RoleClaimType, role)));
}

internal sealed class AccessGate(IHttpContextAccessor accessor, IAuthorizationService auth,
    IAuthorizationPolicyProvider policies, IOptions<SurveyHostingOptions> options)
{
    public async Task CheckAsync(string policy)
    {
        var http = accessor.HttpContext;
        if (http?.User.Identity?.IsAuthenticated != true) throw new SurveySessionException("Sign in required.");
        var o = options.Value;
        var extra = policy switch
        {
            "SurveyManager" => o.Management,
            "SurveyRespondent" => o.Respondent,
            "SurveyRuleDeveloper" => o.Rules,
            "SurveyPlatformAdmin" => o.Platform,
            _ => throw new SurveyApiException(HttpStatusCode.Forbidden)
        };
        async Task Require(AuthorizationPolicy? requirement)
        {
            if (requirement == null || !(await auth.AuthorizeAsync(http.User, http, requirement)).Succeeded)
                throw new SurveyApiException(HttpStatusCode.Forbidden);
        }
        await Require(await policies.GetPolicyAsync(policy));
        if (extra != null) await Require(await policies.GetPolicyAsync(extra));
        else
        {
            await Require(await policies.GetDefaultPolicyAsync());
            if (await policies.GetFallbackPolicyAsync() is {} fallback) await Require(fallback);
        }
    }
}

public static class SurveySetup
{
    // Deployment tool only. Never bind application registration to an anonymous request.
    public static async Task<Guid> RegisterSurveyApplicationAsync(this IServiceProvider services,
        string code, string name, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var registry = new ApplicationRegistry(scope.ServiceProvider.GetRequiredService<IDbContextFactory<SurveyDbContext>>());
        async Task<Guid?> Find()
        {
            for (var offset = 0; ; offset += 100)
            {
                var page = await registry.ListAsync(offset, 100, ct);
                var app = page.SingleOrDefault(a => a.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
                if (app != null)
                {
                    if (!app.IsEnabled || app.Name != name.Trim())
                        throw new InvalidOperationException("Application disabled or registered under a different name.");
                    return app.Id;
                }
                if (page.Count < 100) return null;
            }
        }
        if (await Find() is Guid existing) return existing;
        try { return (await registry.RegisterAsync(code, name, ct)).Id; }
        catch (DbUpdateException)
        {
            if (await Find() is Guid concurrent) return concurrent;
            throw;
        }
    }
}
