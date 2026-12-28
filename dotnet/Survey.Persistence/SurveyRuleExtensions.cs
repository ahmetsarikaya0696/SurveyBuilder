using System.Text.Json;
using Survey.Core;

namespace Survey.Persistence;

public sealed partial class SurveyService
{
    /// <summary>Yetkili bir nihai gönderim için istek kapsamındaki sunucu kurallarını çözer.</summary>
    public Func<IEnumerable<ISurveyRuleExtension>> ResolveRuleExtensions { private get; init; } = static () => [];

    private async Task ValidateExtensionsAsync(Guid surveyId, Guid versionId, JsonElement answers, CancellationToken ct)
    {
        var current = new SurveyRuleTarget(scope.ApplicationId, scope.TenantId, surveyId, versionId);
        AnswerIssue[]? rejected = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            foreach (var extension in ResolveRuleExtensions())
            {
                ct.ThrowIfCancellationRequested();
                var target = extension.Target;
                if (target is null || target.ApplicationId == Guid.Empty || target.SurveyId == Guid.Empty ||
                    target.VersionId == Guid.Empty || target.TenantId != null && !ApplicationScope.ValidId(target.TenantId))
                    throw new RuleRunnerUnavailableException();
                if (target != current) continue;

                var issues = await extension.ValidateAsync(answers, ct);
                ct.ThrowIfCancellationRequested();
                if (issues is null or { Length: > 50 } || issues.Any(i => i is null ||
                    string.IsNullOrWhiteSpace(i.Field) || i.Field.Length > 605 ||
                    string.IsNullOrWhiteSpace(i.Message) || i.Message.Length > 2000))
                    throw new RuleRunnerUnavailableException();
                if (issues.Length == 0) continue;
                rejected = issues;
                break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Sağlayıcının istisna metnini katılımcıya veya hata yanıtına aktarma.
            throw new RuleRunnerUnavailableException();
        }
        if (rejected != null) throw new InvalidSurveyAnswersException(rejected);
    }
}
