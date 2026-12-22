using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SurveyBuilder.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SurveyBuilder.Mvc.Controllers;

namespace SurveyBuilder.Mvc;

/// <summary>Registers compiled MVC views, controllers and a deny-by-default administrator policy.</summary>
public static class Registration
{
    public const string RuleDeveloperPolicy = "SurveyBuilder.Mvc.RuleDeveloper";

    /// <summary>The host can replace SurveyBuilderAdmin with its existing policy; antiforgery remains mandatory.</summary>
    public static IMvcBuilder AddSurveyBuilderMvc(this IServiceCollection services)
    {
        services.TryAddTransient<ISurveyOperations>(sp => sp.GetRequiredService<SurveyClient>());
        services.AddOptions<SurveyRoutes>().BindConfiguration("Survey:Routes")
            .Validate(routes => routes.Valid(), "Invalid or overlapping Survey:Routes prefixes.").ValidateOnStart();
        services.AddOptions<MvcOptions>().Configure<IOptions<SurveyRoutes>>((mvc, routes) =>
            mvc.Conventions.Add(new SurveyRouteConvention(routes.Value)));
        services.AddAuthorization(options =>
        {
            options.AddPolicy(RuleDeveloperPolicy, policy => policy.RequireAuthenticatedUser().RequireRole("SurveyDeveloper"));
            options.AddPolicy("SurveyBuilderAdmin", policy => policy.RequireAuthenticatedUser().RequireRole("SurveyAdministrator"));
            options.AddPolicy("SurveyBuilderPlatform", policy => policy.RequireAuthenticatedUser().RequireRole("SurveyPlatformAdministrator"));
        });
        services.TryAddSingleton<SurveyBuilder.Mvc.Rules.RuleEditorBuffers>();
        services.AddServerSideBlazor().AddHubOptions(options =>
        {
            if (options.MaximumReceiveMessageSize is long limit && limit < 512 * 1024)
                options.MaximumReceiveMessageSize = 512 * 1024;
        });
        return services.AddControllersWithViews().AddApplicationPart(typeof(SurveyBuilderController).Assembly);
    }
}
