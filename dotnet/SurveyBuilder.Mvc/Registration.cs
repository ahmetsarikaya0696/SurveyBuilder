using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Mvc.Controllers;

namespace SurveyBuilder.Mvc;

/// <summary>Registers compiled MVC views, controllers and a deny-by-default administrator policy.</summary>
public static class Registration
{
    /// <summary>The host can replace SurveyBuilderAdmin with its existing policy; antiforgery remains mandatory.</summary>
    public static IMvcBuilder AddSurveyBuilderMvc(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.AddPolicy("SurveyBuilderAdmin", policy => policy.RequireAuthenticatedUser().RequireRole("SurveyAdministrator"));
            options.AddPolicy("SurveyBuilderPlatform", policy => policy.RequireAuthenticatedUser().RequireRole("SurveyPlatformAdministrator"));
        });
        return services.AddControllersWithViews().AddApplicationPart(typeof(SurveyBuilderController).Assembly);
    }
}
