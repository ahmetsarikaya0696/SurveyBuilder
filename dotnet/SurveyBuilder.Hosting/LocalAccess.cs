using SurveyBuilder.Client;

namespace SurveyBuilder.Hosting;

internal sealed partial class LocalOperations : ISurveyAssignmentClient, ISurveyResponseReader, ISurveyCatalog
{
    private static SurveyAssignment Grant(Survey.Persistence.SurveyAssignment row) =>
        new(row.Id, row.UserId, row.OrganizationId, row.ExpiresAtUtc);

    public Task<SurveyAssignment[]> ListAssignmentsAsync(Guid id, Guid versionId, int skip = 0, CancellationToken ct = default) =>
        Run("SurveyManager", async () => (await Service(user.ApplicationId).ListAssignmentsAsync(id, versionId, skip, ct)).Select(Grant).ToArray(), ct);

    public Task<SurveyAssignment> AssignAsync(Guid id, Guid versionId, string? userId, string? organizationId, DateTimeOffset? expiresAtUtc, CancellationToken ct = default) =>
        Run("SurveyManager", async () => Grant(await Service(user.ApplicationId).AssignAsync(id, versionId, userId, organizationId, expiresAtUtc, ct)), ct);

    public Task<SurveyAssignment> RevokeAsync(Guid id, Guid versionId, Guid assignmentId, CancellationToken ct = default) =>
        Run("SurveyManager", async () => Grant(await Service(user.ApplicationId).RevokeAsync(id, versionId, assignmentId, ct)), ct);

    public Task<SurveyResponse> GetMyResponseAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () =>
        {
            var response = await Service(user.ApplicationId).GetMyResponseAsync(id, versionId, ct);
            return new SurveyResponse(response.Id, response.SubjectId, response.SubmittedAt, response.Answers)
                { Title = response.Title, Schema = response.Schema };
        }, ct);

    public Task<SurveyListItem[]> GetAvailableSurveysAsync(int skip = 0, int take = 25, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () => Items(await Service(user.ApplicationId).GetAvailableSurveysAsync(skip, take, ct)).ToArray(), ct);
}
