using System.Net;
using System.Text.Json;

namespace SurveyBuilder.Client;

/// <summary>Opaque lifecycle state returned by the server.</summary>
public enum SurveyStatus
{
    /// <summary>Editable, not available to respondents.</summary>
    Draft,
    /// <summary>Immutable and accepting responses.</summary>
    Published,
    /// <summary>Immutable, not accepting new responses.</summary>
    Closed
}
/// <summary>Detached version including its server-validated Form.io schema.</summary>
public sealed record SurveyVersion(Guid Id, int Number, string Title, JsonElement Schema, SurveyStatus Status, DateTimeOffset? PublishedAt);
/// <summary>Management representation. Return Revision on the next mutation.</summary>
public sealed record SurveyDetails(Guid Id, Guid ApplicationId, Guid Revision, IReadOnlyList<SurveyVersion> Versions);
/// <summary>Application-scoped list entry.</summary>
public sealed record SurveyListItem(Guid Id, string Title);
/// <summary>Receipt preserved across identical submissions.</summary>
public sealed record SurveyReceipt(Guid Id, Guid VersionId, DateTimeOffset SubmittedAt);
/// <summary>Access token provider implemented by the host; never place application secrets in browser bundles.</summary>
public interface ISurveyAccessTokenProvider
{
    /// <summary>Returns a current token with the correct application, subject and permissions for this request.</summary>
    ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken);
}
/// <summary>Signals that the host must restore or refresh the user's delegated session.</summary>
public sealed class SurveySessionException(string message) : InvalidOperationException(message);

/// <summary>Server HTTP failure with a stable status code. Does not include tokens or response bodies.</summary>
public class SurveyApiException(HttpStatusCode statusCode) : HttpRequestException($"Survey API returned HTTP {(int)statusCode}.", null, statusCode);

/// <summary>One authorized response.</summary>
public sealed record SurveyResponse(Guid Id, string SubjectId, DateTimeOffset SubmittedAt, JsonElement Answers)
{
    /// <summary>Original immutable version, supplied only by the respondent read endpoint.</summary>
    public JsonElement? Schema { get; init; }
    /// <summary>Original title, including after closure.</summary>
    public string? Title { get; init; }
}
/// <summary>Bounded response page.</summary>
public sealed record ResponsePage(long Total, IReadOnlyList<SurveyResponse> Items);
/// <summary>Observed counts, without an inferred completion percentage.</summary>
public sealed record QuestionStatistics(string Key, string Label, long Answered, IReadOnlyDictionary<string,long> Choices);
/// <summary>Counts for one version.</summary>
public sealed record SurveyStatistics(Guid VersionId, long Responses, IReadOnlyList<QuestionStatistics> Questions);

/// <summary>Application visible to a platform administrator.</summary>
public sealed record SurveyApplication(Guid Id, string Code, string Name, bool IsEnabled);

/// <summary>Respondent transport implemented by a server token client or a same-origin cookie BFF client.</summary>
public interface ISurveyRespondentClient
{
    /// <summary>Loads the current published version.</summary>
    Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>Submits using the authenticated host identity.</summary>
    Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken cancellationToken = default);
}
