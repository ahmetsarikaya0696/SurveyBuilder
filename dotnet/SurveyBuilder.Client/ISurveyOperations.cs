using System.Text.Json;

namespace SurveyBuilder.Client;

/// <summary>Server operations implemented by remote and in-process adapters.</summary>
public interface ISurveyOperations : ISurveyRespondentClient
{
    /// <inheritdoc cref="SurveyClient.ListAsync"/>
    Task<IReadOnlyList<SurveyListItem>> ListAsync(int skip = 0, int take = 25, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.CreateAsync"/>
    Task<SurveyDetails> CreateAsync(string title, JsonElement schema, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetAsync"/>
    Task<SurveyDetails> GetAsync(Guid id, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.EditAsync"/>
    Task<SurveyDetails> EditAsync(Guid id, Guid versionId, Guid revision, string title, JsonElement schema, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.StartRevisionAsync"/>
    Task<SurveyDetails> StartRevisionAsync(Guid id, Guid revision, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.PublishAsync"/>
    Task<SurveyDetails> PublishAsync(Guid id, Guid versionId, Guid revision, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.CloseAsync"/>
    Task<SurveyDetails> CloseAsync(Guid id, Guid versionId, Guid revision, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetStatisticsAsync"/>
    Task<SurveyStatistics> GetStatisticsAsync(Guid id, Guid versionId, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetResponsesAsync"/>
    Task<ResponsePage> GetResponsesAsync(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetResponsesCsvAsync"/>
    Task<byte[]> GetResponsesCsvAsync(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.ListApplicationsAsync"/>
    Task<IReadOnlyList<SurveyApplication>> ListApplicationsAsync(int skip = 0, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.ListApplicationSurveysAsync"/>
    Task<IReadOnlyList<SurveyListItem>> ListApplicationSurveysAsync(Guid applicationId, int skip = 0, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetApplicationSurveyAsync"/>
    Task<SurveyDetails> GetApplicationSurveyAsync(Guid applicationId, Guid id, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetApplicationStatisticsAsync"/>
    Task<SurveyStatistics> GetApplicationStatisticsAsync(Guid applicationId, Guid id, Guid versionId, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.GetApplicationResponsesAsync"/>
    Task<ResponsePage> GetApplicationResponsesAsync(Guid applicationId, Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default);
    /// <inheritdoc cref="SurveyClient.ListRuleSurveysAsync"/>
    Task<RuleSurvey[]> ListRuleSurveysAsync(int skip, CancellationToken ct = default);
    /// <inheritdoc cref="SurveyClient.ListRuleVersionsAsync"/>
    Task<RuleVersion[]> ListRuleVersionsAsync(Guid id, CancellationToken ct = default);
    /// <inheritdoc cref="SurveyClient.GetRulesAsync"/>
    Task<RuleDocument> GetRulesAsync(Guid id, Guid version, CancellationToken ct = default);
    /// <inheritdoc cref="SurveyClient.CheckRulesAsync"/>
    Task<RuleFeedback> CheckRulesAsync(Guid id, Guid version, RuleEdit edit, CancellationToken ct = default);
    /// <inheritdoc cref="SurveyClient.SaveRulesAsync"/>
    Task<RuleFeedback> SaveRulesAsync(Guid id, Guid version, RuleEdit edit, CancellationToken ct = default);
}
