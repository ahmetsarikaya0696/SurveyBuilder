using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SurveyBuilder.Client;

/// <summary>Same-origin browser transport: cookies and antiforgery only; no central token provider or secret.</summary>
public sealed class SurveyBffClient(HttpClient http) : ISurveyRespondentClient
{
    private readonly string prefix = "survey-response";

    internal SurveyBffClient(HttpClient http, SurveyRoutes routes) : this(http) => prefix = routes.Response;

    /// <summary>Loads the published version through the authenticated host.</summary>
    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default) =>
        Send(new HttpRequestMessage(HttpMethod.Get, $"{prefix}/{id}"), SurveyJsonContext.Default.SurveyVersion, cancellationToken);

    /// <summary>Gets a host antiforgery token and posts a response without replaying failed mutations.</summary>
    public async Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken cancellationToken = default)
    {
        var token = await Send(new HttpRequestMessage(HttpMethod.Get, $"{prefix}/csrf"), SurveyJsonContext.Default.BffAntiforgeryToken, cancellationToken);
        if (string.IsNullOrWhiteSpace(token.Token)) throw new InvalidOperationException("Host antiforgery token is missing.");
        var request = new HttpRequestMessage(HttpMethod.Post, $"{prefix}/{id}/versions/{versionId}") { Content = JsonContent.Create(new BffAnswerRequest(answers), SurveyJsonContext.Default.BffAnswerRequest) };
        request.Headers.Add("RequestVerificationToken", token.Token);
        return await Send(request, SurveyJsonContext.Default.SurveyReceipt, cancellationToken);
    }

    private async Task<T> Send<T>(HttpRequestMessage request, JsonTypeInfo<T> jsonType, CancellationToken ct)
    {
        using (request)
        using (var response = await http.SendAsync(request, ct))
        {
            if (!response.IsSuccessStatusCode) await AnswerProblem.ThrowAsync(response, ct);
            return await response.Content.ReadFromJsonAsync(jsonType, cancellationToken: ct)
                ?? throw new JsonException("Host returned an empty response.");
        }
    }
}
