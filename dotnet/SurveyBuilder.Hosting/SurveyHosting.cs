using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Survey.Api;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SurveyBuilder.Mvc;
using SurveyBuilder.Client;
using Survey.Persistence;

namespace SurveyBuilder.Hosting;

public enum SurveyMode { InProcess = 1, Remote }

public sealed class SurveyHostingOptions
{
    public string PathPrefix { get; set; } = "survey-service";
    public bool ExposeApi { get; set; }
    public Guid ApplicationId { get; set; }
    public Dictionary<string,string> PermissionRoles { get; set; } = new();
    public string TenantIdClaim { get; set; } = "tenant_id";
    public string OrganizationIdClaim { get; set; } = "organization_id";
    public string? UserIdClaim { get; set; }
    public bool RemoteAntiforgery { get; set; }
    public SurveyMode Mode { get; set; }
    public string? Management { get; set; }
    public string? Respondent { get; set; }
    public string? Rules { get; set; }
    public string? Platform { get; set; }
    public string? Health { get; set; }
    internal string?[] Policies => [Management, Respondent, Rules, Platform, Health];
}

public static class SurveyHosting
{
    private sealed class ProtectedRoute { }

    public static IServiceCollection AddSurveyModule(this IServiceCollection services, IConfiguration config,
        Action<DbContextOptionsBuilder>? configureDatabase = null)
    {
        var section = config.GetRequiredSection("Survey:Hosting");
        var mode = section.GetValue<SurveyMode>("Mode");
        services.AddOptions<SurveyHostingOptions>().Bind(section, b => b.ErrorOnUnknownConfiguration = true)
            .Validate(o => Enum.IsDefined(o.Mode) && o.Mode == mode, "Missing or changed Survey hosting mode. Restart required.")
            .Validate(o => ApplicationScope.ValidId(o.TenantIdClaim) && ApplicationScope.ValidId(o.OrganizationIdClaim) &&
                !o.TenantIdClaim.Equals(o.OrganizationIdClaim, StringComparison.OrdinalIgnoreCase), "Invalid survey scope claim types.")
            .Validate(o => o.Policies.All(p => p is null || !string.IsNullOrWhiteSpace(p)),
                "Omit unused host policies instead of supplying blank names.")
            .Validate(o => !string.IsNullOrEmpty(o.PathPrefix) && o.PathPrefix.Length <= 200 &&
                o.PathPrefix.Split('/').All(segment => segment.Length > 0 &&
                    segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')),
                "Survey:Hosting:PathPrefix must be a relative literal path.")
            .Validate(o => o.PermissionRoles.All(pair =>
                pair.Key is "survey.manage" or "survey.respond" or "survey.rules" or "survey.platform"
                && !string.IsNullOrWhiteSpace(pair.Value)), "Invalid Survey permission-to-role mapping.")
            .ValidateOnStart();
        services.AddOptions<Microsoft.AspNetCore.Mvc.MvcOptions>()
            .Configure<IOptions<SurveyHostingOptions>>((mvc, settings) =>
                mvc.Conventions.Add(new SurveyHostPolicies(settings.Value)));
        services.AddHttpContextAccessor();
        services.AddAntiforgery();
        services.AddOptions<IdentityOptions>();
        if (mode == SurveyMode.InProcess)
        {
            services.AddSurveyBuilderMvc();
            services.TryAddScoped<ISurveyUserContext, IdentityContext>();
            if (configureDatabase == null) services.AddSurveyApi(config);
            else
            {
                services.AddDbContextFactory<SurveyDbContext>(configureDatabase);
                services.AddSurveyApi();
                if (config["Survey:Files:Directory"] is { Length: > 0 } directory)
                    services.AddSurveyFiles(directory, config.GetValue("Survey:Files:RequireScan", true));
            }
            services.AddScoped<AccessGate>();
            services.AddScoped<ISurveyOperations, LocalOperations>();
            services.AddScoped<ISurveyFileClient>(sp => (ISurveyFileClient)sp.GetRequiredService<ISurveyOperations>());
            services.AddScoped<ISurveyResponseReader>(sp => (ISurveyResponseReader)sp.GetRequiredService<ISurveyOperations>());
            services.AddScoped<ISurveyAssignmentClient>(sp => (ISurveyAssignmentClient)sp.GetRequiredService<ISurveyOperations>());
            services.AddScoped<ISurveyCatalog>(sp => (ISurveyCatalog)sp.GetRequiredService<ISurveyOperations>());
            services.AddScoped<ISurveyRespondentClient>(sp => sp.GetRequiredService<ISurveyOperations>());
        }
        else if (mode == SurveyMode.Remote)
        {
            services.AddSurveyIntegration(config);
            services.TryAddScoped<ISurveyAuthenticationProvider, TicketBearer>();
            services.AddTransient<SurveyClient>(sp =>
            {
                var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(SurveyClient));
                if (http.BaseAddress?.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("Remote Survey API requires HTTPS.");
                var auth = sp.GetRequiredService<ISurveyAuthenticationProvider>();
                if (sp.GetRequiredService<IOptions<SurveyHostingOptions>>().Value.RemoteAntiforgery)
                    auth = new RemoteCsrf(http, auth);
                return SurveyClient.WithAuthentication(http, auth);
            });
        }
        return services;
    }

    // Call after routing, authentication and authorization.
    public static async Task MapHostedSurveysAsync(this WebApplication app)
    {
        var o = app.Services.GetRequiredService<IOptions<SurveyHostingOptions>>().Value;
        if (o.Mode == SurveyMode.InProcess && o.ApplicationId == Guid.Empty)
            throw new InvalidOperationException("Set Survey:Hosting:ApplicationId after application registration.");
        var provider = app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var map = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SurveyManager"] = o.Management, ["SurveyRespondent"] = o.Respondent,
            ["SurveyRuleDeveloper"] = o.Rules, ["SurveyPlatformAdmin"] = o.Platform
        };
        foreach (var name in o.Policies)
            if (name is not null && (map.ContainsKey(name) || await provider.GetPolicyAsync(name) is null))
                throw new InvalidOperationException($"Unknown or reserved MVC policy: {name}");

        if (o.Mode == SurveyMode.Remote || !o.ExposeApi) return;
        var defaultPolicy = await provider.GetDefaultPolicyAsync();
        var fallback = await provider.GetFallbackPolicyAsync();
        app.UseWhen(ctx => ctx.GetEndpoint()?.Metadata.GetMetadata<ProtectedRoute>() != null, branch =>
        {
            branch.UseMiddleware<SurveyHttpBoundary>();
            branch.Use(async (ctx, next) =>
            {
                if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
                    && !await ctx.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(ctx))
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                await next(ctx);
            });
        });

        var prefix = "/" + o.PathPrefix;
        var group = app.MapGroup(prefix);
        group.MapSurveyApi();
        app.MapGroup(prefix).MapSurveyChallenge();
        ((IEndpointConventionBuilder)group).Finally(endpoint =>
        {
            var metadata = endpoint.Metadata;
            var policies = metadata.OfType<IAuthorizeData>().Select(a => a.Policy)
                .Where(p => p != null && map.ContainsKey(p)).Distinct().ToArray();
            var path = (endpoint as RouteEndpointBuilder)?.RoutePattern.RawText;
            string? policy;
            if (path == prefix + "/health/live" || path == prefix + "/health/ready")
            {
                foreach (var item in metadata.OfType<IAllowAnonymous>().ToArray()) metadata.Remove(item);
                policy = o.Health;
            }
            else
            {
                if (metadata.OfType<IAllowAnonymous>().Any() || policies.Length != 1)
                    throw new InvalidOperationException($"Unclassified Survey endpoint: {path}");
                policy = map[policies[0]!];
            }
            if (policy is not null)
                metadata.Add(new AuthorizeAttribute(policy));
            else
            {
                metadata.Add(defaultPolicy);
                if (fallback is not null && !ReferenceEquals(defaultPolicy, fallback))
                    metadata.Add(fallback);
            }
            metadata.Add(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
            metadata.Add(new ProtectedRoute());
        });
    }
}
