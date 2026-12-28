using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SurveyBuilder.Client;

/// <summary>Same-origin browser transport: cookies and antiforgery only; no central token provider or secret.</summary>
public sealed partial class SurveyBffClient(HttpClient http) : ISurveyDraftClient
{
    private readonly string prefix = "survey-response";

    internal SurveyBffClient(HttpClient http, SurveyRoutes routes) : this(http) => prefix = routes.Response;

    /// <summary>Loads the published version through the authenticated host.</summary>
    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default) =>
        Send(new HttpRequestMessage(HttpMethod.Get, $"{prefix}/{id}"), SurveyJsonContext.Default.SurveyVersion, cancellationToken);

    /// <summary>Gets a host antiforgery token and posts a response without replaying failed mutations.</summary>
    public Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken cancellationToken = default) =>
        SubmitDraftAsync(id, versionId, answers, null, cancellationToken);

    /// <inheritdoc/>
    public Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Send(new(HttpMethod.Get, $"{prefix}/{id}/versions/{versionId}/progress"), SurveyJsonContext.Default.SurveyProgress, ct);

    /// <inheritdoc/>
    public Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, SaveSurveyStep step, CancellationToken ct = default) =>
        Write(HttpMethod.Put, $"{prefix}/{id}/versions/{versionId}/progress", step,
            SurveyJsonContext.Default.SaveSurveyStep, SurveyJsonContext.Default.SurveyProgress, ct);

    /// <inheritdoc/>
    public Task<SurveyReceipt> SubmitDraftAsync(Guid id, Guid versionId, JsonElement answers, Guid? revision, CancellationToken ct = default) =>
        Write(HttpMethod.Post, $"{prefix}/{id}/versions/{versionId}", new BffAnswerRequest(answers, revision),
            SurveyJsonContext.Default.BffAnswerRequest, SurveyJsonContext.Default.SurveyReceipt, ct);

    private async Task<T> Write<TBody,T>(HttpMethod method, string path, TBody body, JsonTypeInfo<TBody> input, JsonTypeInfo<T> output, CancellationToken ct)
    {
        var token = await Send(new(HttpMethod.Get, $"{prefix}/csrf"), SurveyJsonContext.Default.BffAntiforgeryToken, ct);
        if (string.IsNullOrWhiteSpace(token.Token)) throw new InvalidOperationException("Host antiforgery token is missing.");
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, input) };
        request.Headers.Add("RequestVerificationToken", token.Token);
        return await Send(request, output, ct);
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
