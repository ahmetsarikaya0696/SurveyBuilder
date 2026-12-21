# Uygulamanın kendi kimlik doğrulamasını kullanması

MVC sunucusunda Survey:BaseAddress ayarını koruyun. Mevcut AddSurveyIntegration çağrısı yerine

```csharp
builder.Services.AddSurveyIntegrationWithAuthentication<KurumSaglayici>(builder.Configuration);
```

KurumSaglayici, SurveyBuilder.Client.ISurveyAuthenticationProvider uygular.
Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken) içinde
oturumdaki kullanıcı için kimlik bilgilerini yalnız ilgili isteğe ekleyin. Kimlik alınamazsa
SurveySessionException fırlatın. Sağlayıcı scoped çalışır. Client paketini doğrudan kullanıyorsanız
AddSurveyClient yanında AddScoped<ISurveyAuthenticationProvider, KurumSaglayici>() kaydedin.
Eski ISurveyAccessTokenProvider yalnız özel sağlayıcı yoksa kullanılır.
WASM tarafında AddSurveyBffClient değişmez. Gizli bilgiler sunucuda kalır.

## Merkezi API

Hazır Program.cs JWT örneğidir. Kendi .NET 10 Web hostunuzda Survey.Api projesine referans verin.
Aşağıdaki türler kurumunuzun sağlayacağı örnek yer tutuculardır.

```csharp
using Survey.Api;
using Microsoft.AspNetCore.Authentication;

var app = SurveyApiHost.Create(args, builder =>
{
    builder.Services.AddAuthentication("Kurum")
        .AddScheme<AuthenticationSchemeOptions, KurumHandler>("Kurum", _ => { });
    builder.Services.AddScoped<ISurveyUserContext, KurumKullaniciBaglami>();
});
app.Run();
```

ConnectionStrings:Survey ve Survey:RuleRunner ayarları API hostuna aittir.
KurumHandler doğrulanmış ClaimsPrincipal üretmelidir. KurumKullaniciBaglami
sabit Guid ApplicationId, string? UserId ve bool HasPermission(string permission) sağlar.
Kimliği doğrulanmamış başlıklardan veya istek gövdesinden kullanıcı ve uygulama seçmeyin.
Ortak servis hesabı tek başına son kullanıcıyı tanımlamaz.
Varsayılan bağlam application_id, sub ve permission claim'lerini kullanır.
survey.respond için kullanıcı ve uygulama, survey.manage ve survey.rules için uygulama zorunludur.
survey.platform uygulamalar arası yönetim yetkisidir. Tanınmayan izinleri reddedin.
Cookie kullanan tarayıcılar için mevcut antiforgery korumalı BFF yolunu kullanın.
