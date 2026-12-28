# Önceden derlenmiş sunucu kuralları

`ISurveyRuleExtension` ile güvenilir uygulama kodunu veya mevcut bir FluentValidation doğrulayıcısını son gönderime ekleyebilirsiniz. Remote kullanımda kaydı merkezi API'de, InProcess kullanımda sunucu uygulamasında yapın. Tarayıcıya doğrulayıcı gönderilmez. Yönetim paneli ve Excel üzerinden kod eklenemez.

Örnekteki kimlikleri sunucu yapılandırmasından alın. Uygulama, kiracı, anket ve yayımlanmış sürüm birlikte eşleşmelidir. `null` yalnızca kiracısız anketlerle eşleşir. Yeni sürümlere kural otomatik aktarılmaz. Her sunucu örneğine aynı hedefleri dağıtın.

```csharp
using Survey.Core;
using System.Text.Json;

var target = new SurveyRuleTarget(applicationId, tenantId, surveyId, versionId);
builder.Services.AddScoped<ISurveyRuleExtension>(_ => new ReferenceRule(target));

// Bu sürümde "reference" zorunlu bir metin alanıdır.
public sealed class ReferenceRule(SurveyRuleTarget target) : ISurveyRuleExtension
{
    public SurveyRuleTarget Target => target;

    public Task<AnswerIssue[]> ValidateAsync(JsonElement answers, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var code = answers.GetProperty("reference").GetString();
        return Task.FromResult<AnswerIssue[]>(code?.StartsWith("REF-", StringComparison.Ordinal) == true
            ? []
            : [new("reference", "Referans REF- ile başlamalıdır.")]);
    }
}
```

Sunucu yetki ve şema denetiminden sonra kuralları kayıt sırasıyla çalıştırır. Adım taslaklarında çalıştırmaz. İlk hata dizisini HTTP 422 ile döndürür. En fazla 50 hata döndürün. Alan yolu 605, ileti 2000 karakteri aşmamalıdır. İletiye kişisel veri veya iç hata ayrıntısı eklemeyin.

Sağlayıcı hatası veya geçersiz sonuç kaydı engeller ve HTTP 503 ile sonuçlanır. İstek iptalini alt çağrılara iletin. Doğrulayıcıları yan etkisiz yazın. Veritabanı yeniden denemesinde tekrar çalışabilirler. Daha önce kaydedilmiş aynı yanıt için sunucu doğrulayıcıyı tekrar çağırmadan mevcut makbuzu döndürür.
