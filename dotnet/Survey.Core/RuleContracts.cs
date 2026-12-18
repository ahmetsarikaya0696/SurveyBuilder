using System.Text.Json;

#if SURVEY_CLIENT
namespace SurveyBuilder.Client;
#else
namespace Survey.Core;
#endif

/// <summary>Validator metninde bir tabanlı satır ve sütun.</summary>
public sealed record RuleDiagnostic(string Code, string Message, int Line, int Column, bool IsError);

/// <summary>Katılımcıya gösterilecek alan ve hata iletisi.</summary>
public sealed record AnswerIssue(string Field, string Message);

/// <summary>Şemadan türetilen C# alan yolu ve özellik tipi.</summary>
public sealed record RuleField(string Path, string Type, string Label, string[]? Choices = null)
{
    /// <summary>Alan yalnızca bu sorunun belirtilen seçeneği seçildiğinde görünür.</summary>
    public RuleCondition? Condition { get; init; }
}

/// <summary>Şemadaki görünürlük koşulunun tam alan yolu ve seçenek anahtarı.</summary>
public sealed record RuleCondition(string Path, string Value);

/// <summary>Yalnızca yetkili geliştiricinin görebildiği, sürüme ait editör belgesi.</summary>
public sealed record RuleDocument(Guid Revision, int Version, string Title, bool Editable, string Source, RuleField[] Fields);

/// <summary>Derleme, örnek cevap testi veya taslak kaydı sonucu.</summary>
public sealed record RuleFeedback(RuleDiagnostic[] Diagnostics, AnswerIssue[] Issues, Guid? SavedRevision = null)
{
    /// <summary>Editör ve merkezi servisin kabul ettiği en uzun C# belgesi.</summary>
    public const int MaxSourceLength = 32 * 1024;
}

/// <summary>Önizleme ve kayıt aynı revizyon üzerinde çalışır. Örnek cevap gönderimi kayıt oluşturmaz.</summary>
public sealed record RuleEdit(Guid Revision, string Source, JsonElement? Sample = null);

/// <summary>Geliştirici panelinin anket ve sürüm seçimi.</summary>
public sealed record RuleSurvey(Guid Id, string Title);
/// <summary>Kaynak kod içermeyen sürüm listesi.</summary>
public sealed record RuleVersion(Guid Id, int Number, string Title, bool Editable);
