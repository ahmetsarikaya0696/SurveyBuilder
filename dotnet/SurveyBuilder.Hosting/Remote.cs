using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Net.Http.Headers;
using SurveyBuilder.Client;
using System.Net;
using System.Net.Http.Headers;

namespace SurveyBuilder.Hosting;

internal sealed class TicketBearer(ISurveyAccessTokenProvider tokens) : ISurveyAuthenticationProvider
{
    public async Task AuthenticateAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var token = await tokens.GetAccessTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token)) throw new SurveySessionException("Missing delegated token.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }
}

internal sealed record Challenge(string Header, string CookieName, string Token);

internal sealed class RemoteCsrf(HttpClient http, ISurveyAuthenticationProvider auth) : ISurveyAuthenticationProvider
{
    public async Task AuthenticateAsync(HttpRequestMessage request, CancellationToken ct)
    {
        await auth.AuthenticateAsync(request, ct);
        if (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head) return;
        if (request.Headers.Authorization is not { } authorization || request.Headers.Contains("Cookie"))
            throw new SurveySessionException("A delegated Authorization header is required.");
        using var challenge = new HttpRequestMessage(HttpMethod.Get, "session/antiforgery");
        challenge.Headers.Authorization = authorization;
        using var response = await http.SendAsync(challenge, ct);
        if (!response.IsSuccessStatusCode) throw new SurveyApiException(response.StatusCode);
        var pair = await response.Content.ReadFromJsonAsync<Challenge>(ct);
        if (pair == null || pair.Header != "RequestVerificationToken" || string.IsNullOrWhiteSpace(pair.Token)
            || !response.Headers.TryGetValues("Set-Cookie", out var headers))
            throw new SurveyApiException(HttpStatusCode.BadGateway);
        var cookies = SetCookieHeaderValue.ParseList(headers.ToList())
            .Where(c => c.Name.Value == pair.CookieName).ToArray();
        if (cookies.Length != 1 || !cookies[0].Value.HasValue)
            throw new SurveyApiException(HttpStatusCode.BadGateway);
        request.Headers.Add(pair.Header, pair.Token);
        request.Headers.Add("Cookie", $"{cookies[0].Name}={cookies[0].Value}");
    }
}

public static class RemoteProtection
{
    public static void MapSurveyChallenge(this IEndpointRouteBuilder group)
    {
        group.MapGet("/session/antiforgery", (HttpContext http, IAntiforgery csrf,
            Microsoft.Extensions.Options.IOptions<AntiforgeryOptions> options) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var tokens = csrf.GetAndStoreTokens(http);
            return Results.Ok(new Challenge(tokens.HeaderName!, options.Value.Cookie.Name!, tokens.RequestToken!));
        }).RequireAuthorization();
    }
}
