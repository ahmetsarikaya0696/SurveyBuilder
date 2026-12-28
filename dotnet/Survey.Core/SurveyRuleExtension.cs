using System.Text.Json;

namespace Survey.Core;

/// <summary>Sunucu kuralının bağlandığı tek sürüm. Boş kiracı yalnızca kiracısız kayda karşılık gelir.</summary>
public sealed record SurveyRuleTarget(Guid ApplicationId, string? TenantId, Guid SurveyId, Guid VersionId);

/// <summary>Sunucu uygulamasının dağıttığı, önceden derlenmiş ve yan etkisiz son gönderim kuralı.</summary>
public interface ISurveyRuleExtension
{
    /// <summary>Sunucu yapılandırmasından alınan sabit hedef.</summary>
    SurveyRuleTarget Target { get; }

    /// <summary>Geçerli yanıtta boş dizi, aksi halde katılımcıya gösterilebilecek alan hatalarını döndürür.</summary>
    Task<AnswerIssue[]> ValidateAsync(JsonElement answers, CancellationToken cancellationToken);
}
