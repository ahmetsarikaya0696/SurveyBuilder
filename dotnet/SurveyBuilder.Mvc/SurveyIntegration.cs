using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc;

/// <summary>Connects the central API to the host's existing authentication ticket, without issuing new identities.</summary>
public static class SurveyIntegration
{
    /// <summary>Use the host's scoped authentication provider without requiring a ticket token.</summary>
    public static IServiceCollection AddSurveyIntegrationWithAuthentication<TProvider>(
        this IServiceCollection services, IConfiguration configuration)
        where TProvider : class, ISurveyAuthenticationProvider
    {
        services.AddScoped<ISurveyAuthenticationProvider, TProvider>();
        return services.AddSurveyIntegration(configuration);
    }

    /// <summary>Registers MVC and a delegated access-token provider. The host saves its central-API token in its authentication ticket.</summary>
    public static IServiceCollection AddSurveyIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        var address = configuration["Survey:BaseAddress"];
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("Survey:BaseAddress must be the central API's absolute HTTPS address.");
        services.AddSurveyClient(uri);
        services.AddSurveyBuilderMvc();
        services.AddHttpContextAccessor();
        var scheme = configuration["Survey:AuthenticationScheme"];
        services.TryAddScoped<ISurveyAccessTokenProvider>(provider => new AuthenticationTicketTokenProvider(
            provider.GetRequiredService<IHttpContextAccessor>(), scheme));
        return services;
    }

    /// <summary>Uses the existing host's token acquisition/refresh implementation, including Blazor Server circuits.</summary>
    public static IServiceCollection AddSurveyIntegration<TTokenProvider>(this IServiceCollection services, IConfiguration configuration)
        where TTokenProvider : class, ISurveyAccessTokenProvider
    {
        services.AddScoped<ISurveyAccessTokenProvider, TTokenProvider>();
        return services.AddSurveyIntegration(configuration);
    }
}

/// <summary>Reads tokens only from a successfully authenticated server ticket. Never reads bearer tokens from browser-supplied fields.</summary>
public sealed class AuthenticationTicketTokenProvider(IHttpContextAccessor accessor, string? scheme = null) : ISurveyAccessTokenProvider
{
    /// <summary>Returns a delegated, unexpired token; missing authentication or expiry requires host reauthentication/refresh.</summary>
    public async ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var context = accessor.HttpContext ?? throw new InvalidOperationException("No HTTP authentication context. For Blazor Server register the host's circuit-aware ISurveyAccessTokenProvider.");
        var result = await context.AuthenticateAsync(scheme);
        if (!result.Succeeded || result.Principal?.Identity?.IsAuthenticated != true || result.Properties is null)
            throw new SurveySessionException("An authenticated host session is required.");
        var expiry = result.Properties.GetTokenValue("expires_at");
        if (!DateTimeOffset.TryParse(expiry, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt) || expiresAt <= DateTimeOffset.UtcNow.AddSeconds(30))
            throw new SurveySessionException("The delegated access token is missing an expiry or has expired. Refresh or sign in through the host.");
        var token = result.Properties.GetTokenValue("access_token");
        return !string.IsNullOrWhiteSpace(token) ? token : throw new SurveySessionException("The host authentication ticket must contain an access_token for the central Survey API.");
    }
}
