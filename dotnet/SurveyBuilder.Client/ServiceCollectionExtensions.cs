using Microsoft.Extensions.DependencyInjection;

namespace SurveyBuilder.Client;

/// <summary>Dependency injection registration for the typed client.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Registers the client. Register ISurveyAccessTokenProvider separately using the host's identity infrastructure.</summary>
    public static IHttpClientBuilder AddSurveyClient(this IServiceCollection services, Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri || !string.IsNullOrEmpty(baseAddress.UserInfo) ||
            (baseAddress.Scheme != "https" && !(baseAddress.Scheme == "http" && baseAddress.IsLoopback)) ||
            !string.IsNullOrEmpty(baseAddress.Query) || !string.IsNullOrEmpty(baseAddress.Fragment))
            throw new ArgumentException("Use an absolute HTTPS address (HTTP only on loopback), without credentials, query or fragment.", nameof(baseAddress));
        var normalized = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/");
        return services.AddHttpClient<SurveyClient>(client =>
        {
            client.BaseAddress = normalized;
            client.Timeout = TimeSpan.FromSeconds(30);
            client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    }
}
