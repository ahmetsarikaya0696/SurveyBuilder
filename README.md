# SurveyBuilder — C# / Razor / Blazor

Merkezi API ve SQL Server üzerinde uygulama kapsamlı anket tasarlama, yayınlama,
cevaplama ve raporlama. NuGet sürümü: **0.2.0-preview.1**.

**Python, Node.js, npm, Form.io ve özel JavaScript kodu yoktur.** Paket üretimi ve
bütün testler .NET SDK ile çalışır. MVC tasarımcısı normal HTML form gönderimleriyle
çalışır; JavaScript kapalıyken kullanılabilir. Blazor cevaplayıcı C# bileşenidir.
Blazor Server/WASM için Microsoft'un `_framework/blazor.*.js` çalışma zamanı gerekir;
bu, Blazor'un tarayıcı altyapısıdır ve Node.js kurulumu gerektirmez.

## Paketler

| Paket | İşlev |
|---|---|
| SurveyBuilder.Client | Merkezi HTTP istemcisi, DTO, C# sözleşme/cevap doğrulama, WASM BFF istemcisi |
| SurveyBuilder.Mvc | Razor anket tasarımcısı, raporlar, merkezi yönetim, cookie/antiforgery BFF ve kimlik entegrasyonu |
| SurveyBuilder.Blazor | Metin, seçim, koşul ve grup alanlarını C# ile çizen SurveyForm |

.NET 8 ve üzerindeki uyumlu host'larda kullanılabilir. Kaynaktan üretim SDK'sı
`global.json` ile belirlenir. Paketler henüz nuget.org'a yayımlanmadı.

```sh
dotnet msbuild dotnet/Survey.Pack.proj
dotnet add YOUR_PROJECT.csproj package SurveyBuilder.Mvc --version 0.2.0-preview.1 --source ./artifacts/packages
dotnet add YOUR_PROJECT.csproj package SurveyBuilder.Blazor --version 0.2.0-preview.1 --source ./artifacts/packages
```

Paketler `artifacts/packages` dizininde oluşur. Normal .NET/NuGet bağımlılıkları restore edilir;
çevrimdışı kurulumda bu bağımlılıklar da yerel feed'de bulunmalıdır.

## Mevcut uygulamaya bağlantı

Host'un appsettings veya ortam değişkenlerinde şu ayarları sağlayın:

```json
{
  "Survey": {
    "BaseAddress": "https://YOUR-CENTRAL-API/",
    "AuthenticationScheme": "Cookies"
  }
}
```

`BaseAddress` gerçek merkezi servisin adresi; `AuthenticationScheme` mevcut host'un
oturum şemasıdır (Identity kullanılıyorsa örneğin `Identity.Application`). Ortam
karşılıkları `Survey__BaseAddress` ve `Survey__AuthenticationScheme`.

```csharp
using SurveyBuilder.Mvc;

// Host'un mevcut authentication/Identity kayıtlarını koruyun.
builder.Services.AddSurveyIntegration(builder.Configuration);

var app = builder.Build();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapControllers();
app.Run();
```

Varsayılan sağlayıcı, başarılı sunucu authentication ticket'ındaki `access_token`
ve `expires_at` değerlerini okur. Token merkezi API için verilmiş olmalıdır. Identity
cookie'si tek başına API token'ı değildir. Host'un OIDC/token exchange akışı token'ı
elde edip authentication properties'e kaydetmeli; süre dolunca yenilemeli veya
kullanıcıyı tekrar oturum açmaya yönlendirmelidir. Paket token üretmez, audience veya
uygulama kimliği uydurmaz. Tarayıcıdan gönderilen uygulama/kullanıcı alanlarına güvenmez.

Mevcut bir token edinme/yenileme servisiniz varsa ve **Blazor Server circuit** içinde:

```csharp
builder.Services.AddSurveyIntegration<YourExistingTokenProvider>(builder.Configuration);
```

Sağlayıcı `ISurveyAccessTokenProvider` uygular; mevcut kullanıcının yetkili token'ını
her çağrı için döndürür. Blazor Server'da `HttpContext` devre ömrü boyunca mevcut
olmadığından varsayılan HTTP-ticket sağlayıcısı kullanılmaz. Yerel X/Y örneği bu
kayıt ve bileşen akışını çalışır halde gösterir; üretim token servisi kuruma bağlıdır.

MVC yönetici rolü `SurveyAdministrator`; merkezi rapor konsolu rolü ayrı
`SurveyPlatformAdministrator`. Host politikaları değiştirebilir; merkezi API izinleri
ayrıca kontrol edilir. Yönetim `/survey-builder`, merkezi konsol `/survey-platform`.

## Blazor

```razor
@using SurveyBuilder.Blazor
<SurveyForm SurveyId="@surveyId" OnCompleted="@HandleReceipt" />
```

Server'da interaktif render mode ve kullanıcıya bağlı token sağlayıcısını kullanın.
WASM tarafında sadece aynı host'un BFF adresini kaydedin:

```csharp
builder.Services.AddSurveyBffClient(new Uri(builder.HostEnvironment.BaseAddress));
```

BFF için sunucu host'u `AddSurveyIntegration` kullanır. Token tarayıcıya taşınmaz.
Örnek `/wasm` gibi alt yolda sunuluyorsa BFF kök adresini açıkça belirtin.
Blazor framework script'i dışında uygulamaya ait script/style kopyalamak gerekmez.

## Özellikler ve uyumluluk

- Kısa/uzun metin, tekli/çoklu seçim, iç içe gruplar, ortak veya şık başına açıklamalar.
- Seçeneğe bağlı görünürlük ve zorunluluk; gizlenen alanın cevabı C# tarafında temizlenir.
- Razor tasarımcıda ekle/sil/sırala, seçenek/koşul/uzunluk ayarları, hizmet şablonu,
  salt okunur önizleme, taslak/yayın/yeni sürüm/kapatma.
- JSON sözleşmesi ve kalıcı sürümler korunur; eski desteklenen Form.io şemaları okunur.
  Tasarım artık Form.io veya sürükle-bırak kullanmaz. Önizleme koşulları açıklama olarak
  gösterir; gerçek etkileşim Blazor cevaplayıcıdadır.
- Sunucu alanları ve cevapları yeniden doğrular. Keyfi JavaScript, HTML ve uzak veri yoktur.
- JWT `application_id` ve `sub` kapsamı; X uygulaması Y anketlerini göremez.
- Kullanıcı/sürüm başına tek cevap, aynı içeriğe idempotent tekrar, eşzamanlı işlem kontrolü.
- Sayfalı rapor ve formül enjeksiyonuna karşı korumalı CSV.

## .NET doğrulama ve yerel örnek

```sh
dotnet run --project dotnet/Survey.Verify
```

C# runner domain/persistence/API/MVC/Blazor testlerini, gerçek HTTP X/Y örneğini,
üç NuGet paketini ve temiz Client/MVC/Blazor/WASM publish kontrollerini çalıştırır.
CI bunu Python/Node.js olmayan .NET SDK container'ında yürütür. SQL Server CI job'u
ayrıca gerçek migration, concurrency ve readiness kontrollerini çalıştırır.
bUnit native Blazor etkileşimlerini test eder; bu sürümde gerçek tarayıcı otomasyonu yoktur.

```sh
dotnet build dotnet/samples/Survey.SampleHost
# ASPNETCORE_ENVIRONMENT=Development ortam değişkenini ayarladıktan sonra:
dotnet run --project dotnet/samples/Survey.SampleHost --no-build
```

X: `http://127.0.0.1:5091/sample/sign-in`, Y: `http://127.0.0.1:5092/sample/sign-in`.
Geçici merkezi SQLite API: `http://127.0.0.1:5090`. Bu örneğin giriş kısayolu ve
geçici imzalama anahtarı yalnızca geliştirme içindir; NuGet modüllerine dahil değildir.

## Üretim

Merkezi `Survey.Api` için `ConnectionStrings__Survey`, `Authentication__Authority`
ve `Authentication__Audience` gerekir. SQL Server migration'ları ayrı dağıtım adımıdır.
[İşletim kılavuzu](planning/OPERATIONS.md) ayrıntıları içerir.
Gerçek API adresi, kimlik sağlayıcısı ve private feed erişimi olmadan canlı entegrasyon
ve feed yayını tamamlanmış sayılmaz. Kod bu değerleri kaynakta saklamaz.
