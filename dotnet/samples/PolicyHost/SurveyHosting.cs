using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Survey.Api;

namespace SurveyIntegration;

public enum SurveyMode { InProcess = 1, Remote }

public sealed class SurveyHostingOptions
{
    public string PathPrefix { get; set; } = "survey-service";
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

    public static IServiceCollection AddHostedSurveys(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetRequiredSection("Survey:Hosting");
        var mode = section.GetValue<SurveyMode>("Mode");
        services.AddOptions<SurveyHostingOptions>().Bind(section, b => b.ErrorOnUnknownConfiguration = true)
            .Validate(o => Enum.IsDefined(o.Mode) && o.Mode == mode, "Missing or changed Survey hosting mode. Restart required.")
            .Validate(o => o.Mode == SurveyMode.Remote || o.Policies.All(p => p is null || !string.IsNullOrWhiteSpace(p)),
                "Omit unused host policies instead of supplying blank names.")
            .Validate(o => !string.IsNullOrEmpty(o.PathPrefix) && o.PathPrefix.Length <= 200 &&
                o.PathPrefix.Split('/').All(segment => segment.Length > 0 &&
                    segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')),
                "Survey:Hosting:PathPrefix must be a relative literal path.")
            .ValidateOnStart();
        if (mode == SurveyMode.InProcess)
        {
            services.AddAntiforgery();
            services.AddSurveyApi(config);
        }
        return services;
    }

    // Call after routing, authentication and authorization.
    public static async Task MapHostedSurveysAsync(this WebApplication app)
    {
        var o = app.Services.GetRequiredService<IOptions<SurveyHostingOptions>>().Value;
        if (o.Mode == SurveyMode.Remote) return;
        var provider = app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var map = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SurveyManager"] = o.Management, ["SurveyRespondent"] = o.Respondent,
            ["SurveyRuleDeveloper"] = o.Rules, ["SurveyPlatformAdmin"] = o.Platform
        };
        foreach (var name in o.Policies)
            if (name is not null && (map.ContainsKey(name) || await provider.GetPolicyAsync(name) is null))
                throw new InvalidOperationException($"Unknown or reserved MVC policy: {name}");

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
