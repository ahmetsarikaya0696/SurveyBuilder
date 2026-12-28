using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Client;

namespace SurveyBuilder.Blazor;

public static class SurveyBlazorRegistration
{
    /// <summary>Sets component defaults. Register the server or same-origin respondent transport separately.</summary>
    public static IServiceCollection AddSurveyBuilderBlazor(this IServiceCollection services,
        Action<SurveyUiOptions>? configure = null)
    {
        services.AddOptions<SurveyUiOptions>();
        if (configure is not null) services.Configure(configure);
        return services;
    }
}
