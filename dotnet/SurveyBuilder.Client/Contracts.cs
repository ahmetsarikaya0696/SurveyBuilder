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
/// <summary>Server HTTP failure with a stable status code. Does not include tokens or response bodies.</summary>
public sealed class SurveyApiException(HttpStatusCode statusCode) : HttpRequestException($"Survey API returned HTTP {(int)statusCode}.", null, statusCode);
