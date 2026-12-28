using Microsoft.Extensions.DependencyInjection;

namespace SurveyBuilder.Client;

/// <summary>Dependency injection registration for the typed client.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Registers browser-safe cookie BFF transport. baseAddress must be the consuming application's origin/base path.</summary>
    public static IServiceCollection AddSurveyBffClient(this IServiceCollection services, Uri baseAddress)
    {
        if (!baseAddress.IsAbsoluteUri || (baseAddress.Scheme != "https" && !(baseAddress.Scheme == "http" && baseAddress.IsLoopback)) ||
            !string.IsNullOrEmpty(baseAddress.UserInfo) || !string.IsNullOrEmpty(baseAddress.Query) || !string.IsNullOrEmpty(baseAddress.Fragment))
            throw new ArgumentException("Use the same-origin HTTPS host base address.", nameof(baseAddress));
        services.AddOptions<SurveyRoutes>().Validate(routes => routes.Valid(), "Invalid survey routes.");
        services.AddHttpClient(nameof(SurveyBffClient), client => { client.BaseAddress = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/"); client.Timeout = TimeSpan.FromSeconds(30); client.MaxResponseContentBufferSize = 4 * 1024 * 1024; })
            .AddTypedClient<SurveyBffClient>((http, sp) =>
                new SurveyBffClient(http, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SurveyRoutes>>().Value));
        services.AddTransient<ISurveyRespondentClient>(provider => provider.GetRequiredService<SurveyBffClient>());
        services.AddTransient<ISurveyFileClient>(provider => provider.GetRequiredService<SurveyBffClient>());
        services.AddTransient<ISurveyResponseReader>(provider => provider.GetRequiredService<SurveyBffClient>());
        services.AddTransient<ISurveyCatalog>(provider => provider.GetRequiredService<SurveyBffClient>());
        return services;
    }

    /// <summary>Registers the client. Register ISurveyAuthenticationProvider or ISurveyAccessTokenProvider separately using the host's identity infrastructure.</summary>
    public static IHttpClientBuilder AddSurveyClient(this IServiceCollection services, Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri || !string.IsNullOrEmpty(baseAddress.UserInfo) ||
            (baseAddress.Scheme != "https" && !(baseAddress.Scheme == "http" && baseAddress.IsLoopback)) ||
            !string.IsNullOrEmpty(baseAddress.Query) || !string.IsNullOrEmpty(baseAddress.Fragment))
            throw new ArgumentException("Use an absolute HTTPS address (HTTP only on loopback), without credentials, query or fragment.", nameof(baseAddress));
        var normalized = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/");
        services.AddTransient<ISurveyRespondentClient>(provider => provider.GetRequiredService<SurveyClient>());
        services.AddTransient<ISurveyFileClient>(provider => provider.GetRequiredService<SurveyClient>());
        services.AddTransient<ISurveyResponseReader>(provider => provider.GetRequiredService<SurveyClient>());
        services.AddTransient<ISurveyCatalog>(provider => provider.GetRequiredService<SurveyClient>());
        services.AddTransient<ISurveyAssignmentClient>(provider => provider.GetRequiredService<SurveyClient>());
        return services.AddHttpClient(nameof(SurveyClient), client =>
        {
            client.BaseAddress = normalized;
            client.Timeout = TimeSpan.FromSeconds(30);
            client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
          .AddTypedClient<SurveyClient>((http, provider) =>
              provider.GetService<ISurveyAuthenticationProvider>() is { } auth
                  ? SurveyClient.WithAuthentication(http, auth)
                  : new SurveyClient(http, provider.GetRequiredService<ISurveyAccessTokenProvider>()));
    }
}
