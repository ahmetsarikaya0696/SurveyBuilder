using System.Text.Json;

namespace Survey.Core;

/// <summary>Yalnızca merkezi sunucu ile tek kullanımlık işçi arasındaki protokol.</summary>
public sealed record RuleJob(string Action, JsonElement? Schema = null, string? Source = null,
    byte[]? Assembly = null, JsonElement? Answers = null);

/// <summary>Derleme çıktısı merkezi sunucuda kalır.</summary>
public sealed record RuleOutput(RuleDiagnostic[] Diagnostics, AnswerIssue[] Issues, byte[]? Assembly = null);

/// <summary>Derleme ve çalıştırmanın işletim sistemi düzeyinde yalıtıldığı sınır.</summary>
public interface IRuleRunner
{
    /// <summary>Derler veya yayımlanmış bir validator'ı tek cevap üzerinde çalıştırır.</summary>
    Task<RuleOutput> RunAsync(RuleJob job, CancellationToken cancellationToken);
}

/// <summary>İşçi yoksa, süre aşılırsa veya protokol bozulursa cevap kabul edilmez.</summary>
public sealed class RuleRunnerUnavailableException() : Exception("Validasyon işçisi yanıt veremedi.");

/// <summary>Yayımlama sırasında mevcut şemaya uymayan validator.</summary>
public sealed class RuleCompilationException() : Exception("Validator derlenemedi.");

/// <summary>Yayımlanmış validator tarafından reddedilen cevap.</summary>
public sealed class InvalidSurveyAnswersException(AnswerIssue[] issues) : Exception("Anket cevaplarını kontrol edin.")
{
    /// <summary>Katılımcının düzeltebileceği alanlar.</summary>
    public AnswerIssue[] Issues { get; } = issues;
}
