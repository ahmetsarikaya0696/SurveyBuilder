using System.Text.Json;

namespace SurveyBuilder.Client;

/// <summary>Optional respondent capability. Version and subject are verified by the service.</summary>
public interface ISurveyDraftClient : ISurveyRespondentClient
{
    /// <summary>Load the current subject's draft or completion status.</summary>
    Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, CancellationToken ct = default);
    /// <summary>Persist a validated page and return its new revision.</summary>
    Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, SaveSurveyStep step, CancellationToken ct = default);
    /// <summary>Finalize the matching draft atomically.</summary>
    Task<SurveyReceipt> SubmitDraftAsync(Guid id, Guid versionId, JsonElement answers, Guid? revision, CancellationToken ct = default);
}

public sealed partial class SurveyClient : ISurveyDraftClient
{
    /// <inheritdoc/>
    public Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Send<SurveyProgress>(HttpMethod.Get, $"api/surveys/{id}/versions/{versionId}/progress", null, ct);

    /// <inheritdoc/>
    public Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, SaveSurveyStep step, CancellationToken ct = default) =>
        Send<SurveyProgress>(HttpMethod.Put, $"api/surveys/{id}/versions/{versionId}/progress", step, ct);

    /// <inheritdoc/>
    public Task<SurveyReceipt> SubmitDraftAsync(Guid id, Guid versionId, JsonElement answers, Guid? revision, CancellationToken ct = default) =>
        Send<SurveyReceipt>(HttpMethod.Post, $"api/surveys/{id}/versions/{versionId}/responses", new { answers, revision }, ct);
}
