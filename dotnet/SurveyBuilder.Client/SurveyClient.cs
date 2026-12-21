using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace SurveyBuilder.Client;

/// <summary>Typed central-service client. Mutations are never retried automatically.</summary>
public sealed partial class SurveyClient : ISurveyRespondentClient
{
    private readonly HttpClient httpClient;
    private readonly ISurveyAuthenticationProvider authentication;

    /// <summary>Retains the existing Bearer client constructor.</summary>
    public SurveyClient(HttpClient httpClient, ISurveyAccessTokenProvider tokenProvider)
        : this(httpClient, new BearerProvider(tokenProvider)) { }

    private SurveyClient(HttpClient http, ISurveyAuthenticationProvider provider)
        => (httpClient, authentication) = (http, provider);

    /// <summary>Creates a client using the host's per-request authentication strategy.</summary>
    public static SurveyClient WithAuthentication(HttpClient http, ISurveyAuthenticationProvider provider)
        => new(http, provider);
    /// <summary>Lists surveys visible to the current management token.</summary>
    public Task<IReadOnlyList<SurveyListItem>> ListAsync(int skip = 0, int take = 25, CancellationToken cancellationToken = default) =>
        Send<IReadOnlyList<SurveyListItem>>(HttpMethod.Get, $"api/management/surveys/?skip={skip}&take={take}", null, cancellationToken);
    /// <summary>Creates a draft using the narrow server schema contract.</summary>
    public Task<SurveyDetails> CreateAsync(string title, JsonElement schema, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Post, "api/management/surveys/", new { title, schema }, cancellationToken);
    /// <summary>Loads management history, including drafts.</summary>
    public Task<SurveyDetails> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Get, $"api/management/surveys/{id}", null, cancellationToken);
    /// <summary>Edits a draft with optimistic concurrency.</summary>
    public Task<SurveyDetails> EditAsync(Guid id, Guid versionId, Guid revision, string title, JsonElement schema, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Put, $"api/management/surveys/{id}/versions/{versionId}", new { revision, title, schema }, cancellationToken);
    /// <summary>Creates a new draft from the latest version.</summary>
    public Task<SurveyDetails> StartRevisionAsync(Guid id, Guid revision, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Post, $"api/management/surveys/{id}/versions", new { revision }, cancellationToken);
    /// <summary>Publishes a draft and closes the previous version.</summary>
    public Task<SurveyDetails> PublishAsync(Guid id, Guid versionId, Guid revision, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Post, $"api/management/surveys/{id}/versions/{versionId}/publish", new { revision }, cancellationToken);
    /// <summary>Closes a version without deleting responses.</summary>
    public Task<SurveyDetails> CloseAsync(Guid id, Guid versionId, Guid revision, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Post, $"api/management/surveys/{id}/versions/{versionId}/close", new { revision }, cancellationToken);
    /// <summary>Loads only the current published version for a respondent.</summary>
    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default) =>
        Send<SurveyVersion>(HttpMethod.Get, $"api/surveys/{id}", null, cancellationToken);
    /// <summary>Submits for the subject in the token; neither application nor subject can be supplied in the body.</summary>
    public Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken cancellationToken = default) =>
        Send<SurveyReceipt>(HttpMethod.Post, $"api/surveys/{id}/versions/{versionId}/responses", new { answers }, cancellationToken);

    /// <summary>Gets application-scoped observed counts for one version.</summary>
    public Task<SurveyStatistics> GetStatisticsAsync(Guid id, Guid versionId, CancellationToken cancellationToken = default) =>
        Send<SurveyStatistics>(HttpMethod.Get, $"api/management/surveys/{id}/versions/{versionId}/statistics", null, cancellationToken);
    /// <summary>Gets at most ten responses per page.</summary>
    public Task<ResponsePage> GetResponsesAsync(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default) =>
        Send<ResponsePage>(HttpMethod.Get, $"api/management/surveys/{id}/versions/{versionId}/responses?skip={skip}&take=10", null, cancellationToken);
    /// <summary>Downloads one CSV page with spreadsheet formula protection.</summary>
    public async Task<byte[]> GetResponsesCsvAsync(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/management/surveys/{id}/versions/{versionId}/responses.csv?skip={skip}");
        await AuthenticateAsync(request, cancellationToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) await AnswerProblem.ThrowAsync(response, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>Lists applications; requires survey.platform permission.</summary>
    public Task<IReadOnlyList<SurveyApplication>> ListApplicationsAsync(int skip = 0, CancellationToken cancellationToken = default) =>
        Send<IReadOnlyList<SurveyApplication>>(HttpMethod.Get, $"api/platform/applications/?skip={skip}&take=25", null, cancellationToken);
    /// <summary>Lists a selected application's surveys for a platform administrator.</summary>
    public Task<IReadOnlyList<SurveyListItem>> ListApplicationSurveysAsync(Guid applicationId, int skip = 0, CancellationToken cancellationToken = default) =>
        Send<IReadOnlyList<SurveyListItem>>(HttpMethod.Get, $"api/platform/applications/{applicationId}/surveys?skip={skip}&take=25", null, cancellationToken);
    /// <summary>Loads version identities for platform reporting.</summary>
    public Task<SurveyDetails> GetApplicationSurveyAsync(Guid applicationId, Guid id, CancellationToken cancellationToken = default) =>
        Send<SurveyDetails>(HttpMethod.Get, $"api/platform/applications/{applicationId}/surveys/{id}", null, cancellationToken);
    /// <summary>Gets statistics for a platform-selected application.</summary>
    public Task<SurveyStatistics> GetApplicationStatisticsAsync(Guid applicationId, Guid id, Guid versionId, CancellationToken cancellationToken = default) =>
        Send<SurveyStatistics>(HttpMethod.Get, $"api/platform/applications/{applicationId}/surveys/{id}/versions/{versionId}/statistics", null, cancellationToken);
    /// <summary>Gets a response page for a platform-selected application.</summary>
    public Task<ResponsePage> GetApplicationResponsesAsync(Guid applicationId, Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default) =>
        Send<ResponsePage>(HttpMethod.Get, $"api/platform/applications/{applicationId}/surveys/{id}/versions/{versionId}/responses?skip={skip}", null, cancellationToken);

    private Task AuthenticateAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (httpClient.BaseAddress is { } address)
            request.RequestUri = new Uri(address, request.RequestUri!);
        return authentication.AuthenticateAsync(request, ct);
    }

    private sealed class BearerProvider(ISurveyAccessTokenProvider tokens) : ISurveyAuthenticationProvider
    {
        public async Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = await tokens.GetAccessTokenAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(token)) throw new SurveySessionException("A survey access token is required.");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    private async Task<T> Send<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        await AuthenticateAsync(request, cancellationToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) await AnswerProblem.ThrowAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new JsonException("Survey API returned an empty response.");
    }
}

/** <summary>Authenticates each outgoing request. Throw if credentials cannot be obtained.</summary> */
public interface ISurveyAuthenticationProvider
{
    /// <summary>Apply credentials only to this request, never to shared default headers.</summary>
    Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}
