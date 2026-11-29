using System.Net;
using System.Net.Http.Json;

namespace SurveyBuilder.Client;

/// <summary>Yalnızca kimliği doğrulanmış geliştirici için kaynak kod ve derleme uçları.</summary>
public sealed partial class SurveyClient
{
    private static string RuleUri(Guid id, Guid version) => $"api/developer/surveys/{id}/versions/{version}/rules/";

    /// <summary>Geliştiricinin kendi uygulamasındaki anketleri listeler.</summary>
    public Task<RuleSurvey[]> ListRuleSurveysAsync(int skip, CancellationToken ct = default) =>
        Send<RuleSurvey[]>(HttpMethod.Get, $"api/developer/surveys/?skip={skip}", null, ct);

    /// <summary>Anket sürümlerini geliştirici kapsamıyla listeler.</summary>
    public Task<RuleVersion[]> ListRuleVersionsAsync(Guid id, CancellationToken ct = default) =>
        Send<RuleVersion[]>(HttpMethod.Get, $"api/developer/surveys/{id}/versions", null, ct);

    /// <summary>Belgeyi ve anketin tipli alan listesini alır.</summary>
    public Task<RuleDocument> GetRulesAsync(Guid id, Guid version, CancellationToken ct = default) =>
        Send<RuleDocument>(HttpMethod.Get, RuleUri(id, version), null, ct);

    /// <summary>Örnek verilmişse cevap kaydetmeden gerçek validator'ı dener.</summary>
    public Task<RuleFeedback> CheckRulesAsync(Guid id, Guid version, RuleEdit edit, CancellationToken ct = default) =>
        Send<RuleFeedback>(HttpMethod.Post, RuleUri(id, version) + "check", edit, ct);

    /// <summary>Derlenebilen kuralları sürüm kontrolüyle taslağa kaydeder.</summary>
    public Task<RuleFeedback> SaveRulesAsync(Guid id, Guid version, RuleEdit edit, CancellationToken ct = default) =>
        Send<RuleFeedback>(HttpMethod.Put, RuleUri(id, version), edit, ct);
}

/// <summary>Merkezi validator'ın alan bazında döndürdüğü hatalar.</summary>
public sealed class SurveyAnswerException(AnswerIssue[] issues) : SurveyApiException(HttpStatusCode.UnprocessableEntity)
{
    /// <summary>Geliştiricinin FluentValidation ile tanımladığı iletiler.</summary>
    public AnswerIssue[] Issues { get; } = issues;
}

internal sealed record AnswerProblem(AnswerIssue[]? Issues)
{
    public static async Task ThrowAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            var problem = await response.Content.ReadFromJsonAsync(SurveyJsonContext.Default.AnswerProblem, cancellationToken: ct);
            if (problem?.Issues is { Length: > 0 }) throw new SurveyAnswerException(problem.Issues);
        }
        throw new SurveyApiException(response.StatusCode);
    }
}
