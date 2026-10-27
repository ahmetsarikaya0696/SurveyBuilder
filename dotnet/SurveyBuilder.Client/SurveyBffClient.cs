using System.Net.Http.Json;
using System.Text.Json;

namespace SurveyBuilder.Client;

/// <summary>Same-origin browser transport: cookies and antiforgery only; no central token provider or secret.</summary>
public sealed class SurveyBffClient(HttpClient http) : ISurveyRespondentClient
{
    /// <summary>Loads the published version through the authenticated host.</summary>
    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default) =>
        Send<SurveyVersion>(new HttpRequestMessage(HttpMethod.Get, $"survey-response/{id}"), cancellationToken);

    /// <summary>Gets a host antiforgery token and posts a response without replaying failed mutations.</summary>
    public async Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken cancellationToken = default)
    {
        var token = await Send<AntiforgeryToken>(new HttpRequestMessage(HttpMethod.Get, "survey-response/csrf"), cancellationToken);
        if (string.IsNullOrWhiteSpace(token.Token)) throw new InvalidOperationException("Host antiforgery token is missing.");
        var request = new HttpRequestMessage(HttpMethod.Post, $"survey-response/{id}/versions/{versionId}") { Content = JsonContent.Create(new { answers }) };
        request.Headers.Add("RequestVerificationToken", token.Token);
        return await Send<SurveyReceipt>(request, cancellationToken);
    }

    private async Task<T> Send<T>(HttpRequestMessage request, CancellationToken ct)
    {
        using (request)
        using (var response = await http.SendAsync(request, ct))
        {
            if (!response.IsSuccessStatusCode) throw new SurveyApiException(response.StatusCode);
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                ?? throw new InvalidOperationException("Host returned an empty response.");
        }
    }
    private sealed record AntiforgeryToken(string Token);
}
