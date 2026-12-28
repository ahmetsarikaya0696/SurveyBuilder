namespace SurveyBuilder.Client;

/// <summary>Optional read-only access to the caller's own completed answers.</summary>
public interface ISurveyResponseReader
{
    /// <summary>Reads this user's response to a specific version.</summary>
    Task<SurveyResponse> GetMyResponseAsync(Guid id, Guid versionId, CancellationToken ct = default);
}

/// <summary>Published surveys available to the caller.</summary>
public interface ISurveyCatalog
{
    /// <summary>Lists by authenticated application, tenant, user and organization.</summary>
    Task<SurveyListItem[]> GetAvailableSurveysAsync(int skip = 0, int take = 25, CancellationToken ct = default);
}

/// <summary>One recipient of a version, optionally time limited.</summary>
public sealed record SurveyAssignment(Guid Id, string? UserId, string? OrganizationId, DateTimeOffset? ExpiresAtUtc);

/// <summary>Management-only grants. Target IDs identify recipients, never the caller.</summary>
public interface ISurveyAssignmentClient
{
    /// <summary>Lists up to 25 grants.</summary>
    Task<SurveyAssignment[]> ListAssignmentsAsync(Guid id, Guid versionId, int skip = 0, CancellationToken ct = default);
    /// <summary>Grants one user or one organization access.</summary>
    Task<SurveyAssignment> AssignAsync(Guid id, Guid versionId, string? userId, string? organizationId, DateTimeOffset? expiresAtUtc, CancellationToken ct = default);
    /// <summary>Revokes a grant without deleting its history.</summary>
    Task<SurveyAssignment> RevokeAsync(Guid id, Guid versionId, Guid assignmentId, CancellationToken ct = default);
}

public sealed partial class SurveyClient : ISurveyAssignmentClient, ISurveyResponseReader, ISurveyCatalog
{
    private static string Grants(Guid id, Guid versionId) => $"api/management/surveys/{id}/versions/{versionId}/assignments/";

    /// <inheritdoc/>
    public Task<SurveyAssignment[]> ListAssignmentsAsync(Guid id, Guid versionId, int skip = 0, CancellationToken ct = default) =>
        Send<SurveyAssignment[]>(HttpMethod.Get, Grants(id, versionId) + $"?skip={skip}", null, ct);

    /// <inheritdoc/>
    public Task<SurveyAssignment> AssignAsync(Guid id, Guid versionId, string? userId, string? organizationId, DateTimeOffset? expiresAtUtc, CancellationToken ct = default) =>
        Send<SurveyAssignment>(HttpMethod.Post, Grants(id, versionId), new { userId, organizationId, expiresAtUtc }, ct);

    /// <inheritdoc/>
    public Task<SurveyAssignment> RevokeAsync(Guid id, Guid versionId, Guid assignmentId, CancellationToken ct = default) =>
        Send<SurveyAssignment>(HttpMethod.Delete, Grants(id, versionId) + assignmentId, null, ct);

    /// <inheritdoc/>
    public Task<SurveyResponse> GetMyResponseAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Send<SurveyResponse>(HttpMethod.Get, $"api/surveys/{id}/versions/{versionId}/mine", null, ct);

    /// <inheritdoc/>
    public Task<SurveyListItem[]> GetAvailableSurveysAsync(int skip = 0, int take = 25, CancellationToken ct = default) =>
        Send<SurveyListItem[]>(HttpMethod.Get, $"api/surveys/?skip={skip}&take={take}", null, ct);
}

public sealed partial class SurveyBffClient : ISurveyResponseReader, ISurveyCatalog
{
    /// <inheritdoc/>
    public Task<SurveyResponse> GetMyResponseAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Send(new(HttpMethod.Get, $"{prefix}/{id}/versions/{versionId}/mine"), SurveyJsonContext.Default.SurveyResponse, ct);

    /// <inheritdoc/>
    public Task<SurveyListItem[]> GetAvailableSurveysAsync(int skip = 0, int take = 25, CancellationToken ct = default) =>
        Send(new(HttpMethod.Get, $"{prefix}/available?skip={skip}&take={take}"), SurveyJsonContext.Default.SurveyListItemArray, ct);
}
