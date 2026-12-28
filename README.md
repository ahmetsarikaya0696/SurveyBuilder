# SurveyBuilder — C# / Razor / Blazor

Merkezi API ve SQL Server üzerinde uygulama kapsamlı anket tasarlama, yayınlama,
cevaplama ve raporlama. Projelerdeki paket sürümü **0.4.0-preview.4**.

**Yükseltmeden önce** [geçiş adımlarını](planning/OPERATIONS.md) okuyun.
Katılımcının erişebilmesi için artık her sürüme kullanıcı veya kurum ataması gerekir.
Bu kural mevcut sürümleri de kapsar. Yeni migration yalnızca `SurveyDbContext` içindir.
Başka bir uygulamanın anketlerini veya verilerini kendiliğinden taşımaz.

[Örnek anket ve kurulum](planning/HOST_INTEGRATION.md) · [İzinler ve HTTP yolları](planning/CENTRAL_SERVICE.md) · [Dosyalar](planning/ATTACHMENTS.md) · [Excel](dotnet/SurveyBuilder.Excel/README.md)

**Python, Node.js, npm, Form.io ve özel JavaScript kodu yoktur.** Paket üretimi ve
bütün testler .NET SDK ile çalışır. MVC tasarımcısı normal HTML form gönderimleriyle
çalışır; JavaScript kapalıyken kullanılabilir. Blazor cevaplayıcı C# bileşenidir.
Blazor Server/WASM için Microsoft'un `_framework/blazor.*.js` çalışma zamanı gerekir;
bu, Blazor'un tarayıcı altyapısıdır ve Node.js kurulumu gerektirmez.

## Paketler

| Paket | İşlev |
|---|---|
| SurveyBuilder.Client | Merkezi HTTP istemcisi, DTO, C# sözleşme/cevap doğrulama, WASM BFF istemcisi |
| SurveyBuilder.Mvc | Razor anket tasarımcısı, C# validasyon editörü, raporlar, merkezi yönetim, cookie/antiforgery BFF ve kimlik entegrasyonu |
| SurveyBuilder.Hosting | MVC, Identity, doğrudan servis çağrıları ve uzak API entegrasyonu |
| SurveyBuilder.Api | Bağımsız .NET 10 API, SQL Server ve EF Core migration desteği |
| SurveyBuilder.Blazor | Adımlı form, diyalog, taslak devamı ve salt okunur yanıt |
| SurveyBuilder.Excel | İsteğe bağlı Excel tanımı, önizleme, yeni taslak ve dışa aktarma |

.NET 10 host'larda kullanılabilir. Kaynaktan üretim SDK'sı
`global.json` ile belirlenir. Paketler henüz nuget.org'a yayımlanmadı.

```sh
dotnet msbuild dotnet/Survey.Pack.proj
dotnet add YOUR_PROJECT.csproj package SurveyBuilder.Mvc --version 0.4.0-preview.4 --source ./artifacts/packages
dotnet add YOUR_PROJECT.csproj package SurveyBuilder.Blazor --version 0.4.0-preview.4 --source ./artifacts/packages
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
// Özel C# editörünü etkinleştiren klasik MVC host'unda app.MapBlazorHub() çağırın.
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

## Docker olmadan yerel geliştirme

Standart anketler ve şema doğrulaması için Docker gerekmez. C# ile yazılan özel
FluentValidation kuralları varsayılan olarak izole container işçisi gerektirir.
**Yalnızca güvendiğiniz kural kaynaklarını geliştirme ortamında** denemek için
ayrı bir .NET process çalıştıran opt-in mod kullanılabilir:

```sh
dotnet build dotnet/Survey.RuleWorker
dotnet run --project dotnet/samples/Survey.SampleHost
```

Merkezi API için `ASPNETCORE_ENVIRONMENT=Development` ve şu ayarları kullanın:

```json
{
  "Survey": {
    "RuleRunner": "LocalDevelopment",
    "LocalWorkerPath": "C:\\absolute\\path\\Survey.RuleWorker.dll"
  }
}
```

Linux/macOS için de tam (absolute) DLL yolu gereklidir. `LocalDevelopment`
modu Development dışında açıkça reddedilir. İşçi ayrı süreçte çalışır, zaman
aşımı ve yanıt boyutu sınırlıdır; **bu bir güvenlik sandbox'ı değildir**.
Özel C# kaynak kodunu güvenilmeyen kullanıcılardan kabul etmeyin.
Üretimde güvenilmeyen kod için container veya eşdeğer OS izolasyonu gerekir.
Docker olmadan güvenli üretim seçeneği, uygulamada önceden derlenmiş/güvenilir
validator kullanmak ya da editörden özel C# çalıştırmayı kapatmaktır.

## FluentValidation editörü

Yönetim panelinde bildirimsel kurallar düzenlenir. Ayrı C# geliştirici sayfası varsayılan olarak kapalıdır.
Güvenilir geliştirici ortamında `Survey:Ui:EnableDeveloperEditor=true` ile açtıktan sonra
`/survey-builder/rules` adresinden anketi ve sürümü seçin. Host üzerindeki `SurveyDeveloper` rolü ile
merkezi API token'ındaki `survey.rules` izni ve `application_id` birlikte kullanılır.
MVC host'una `MapBlazorHub()` ekleyin. `MapRazorComponents<App>().AddInteractiveServerRenderMode()`
kullanan host'larda bu uç zaten eşlenmiştir.

`SurveyValidator.cs` alanında şemadan üretilen `Answers` modeli için bir
`AbstractValidator<Answers>` yazın. Metin ve tekli seçim alanları `string?`,
çoklu seçimler seçili anahtarların `string[]` dizisi, gruplar iç içe C# nesneleridir.
Örneğin depodaki hizmet anketinde olumsuz yanıta bir açıklama kuralı eklenebilir.

```csharp
public sealed class SurveyValidator : AbstractValidator<Answers>
{
    public SurveyValidator()
    {
        RuleFor(x => x.service.comment)
            .MinimumLength(10)
            .When(x => x.service.selection == "no")
            .WithMessage("Olumsuz yanıtta en az 10 karakterlik açıklama yazın.");
    }
}
```

Yazarken Roslyn sözdizimi hatasının kodunu, satırını ve sütununu gösterir.
Hata satırını seçerek düzenleyebilir, alan yolunu tamamlayabilir veya alan
listesinden kural ekleyebilirsiniz. Koşullu sorularda şablon, tekli veya çoklu
seçimin görünürlük koşulunu `When` ile ekler. Şemayı sonradan değiştirirseniz
mevcut koddaki koşulu da kontrol edin. **Derle** tipleri ve FluentValidation çağrılarını
da denetler. **Örnekle çalıştır** JSON cevabını geçerli metinle sınar ve alan
hatalarını gösterir. Örnek test cevap kaydı oluşturmaz. `When`, `MustAsync`,
`RuleForEach`, `RuleSet` ve aynı belgede yazılan yardımcı validator'lar kullanılabilir.

**Taslağa kaydet** geçerli kodu o sürüme bağlar. Kaynak metni silip kaydetmek özel
kuralları kaldırır. Yayım sırasında kod güncel şemayla tekrar derlenir. Merkezi API
her gönderimde şemanın yapısal kontrollerini ve o sürümün yayımlanmış kurallarını
uygular. Katılımcı reddedilen alan ve geliştiricinin yazdığı iletiyi görür.
Yayımlanmış sürüm salt okunurdur. Yeni taslak kuralları devralır.

Merkezi API için SQL migration ve yalıtılmış .NET işçisinin kurulumu gerekir.
Tüketici uygulamalar MVC paketini ve mevcut kimlik entegrasyonunu kullanır.
[Merkezi validasyon işçisinin kurulumu](planning/OPERATIONS.md#validasyon-i%C5%9F%C3%A7isi)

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
Host sayfasında Blazor'un ürettiği `{UygulamaAdı}.styles.css` dosyasını yükleyin.
Bu dosya, etiketleri ekran okuyucularda erişilebilir tutan bileşen stillerini içerir.
El ile stil veya betik kopyalamanız gerekmez.

## Özellikler ve uyumluluk

- Kısa ve uzun metin, tekli ve çoklu seçim, iç içe gruplar, tarih, sayı ve dosya alanları.
- Adım kaydı, sürdürme, koşullu zorunluluk, aralık, regex ve alanlar arası karşılaştırma.
- Seçeneğe bağlı görünürlük ve zorunluluk; gizlenen alanın cevabı C# tarafında temizlenir.
- Razor tasarımcıda ekle/sil/sırala, seçenek/koşul/uzunluk ayarları, hizmet şablonu,
  salt okunur önizleme, taslak/yayın/yeni sürüm/kapatma.
- JSON sözleşmesi ve kalıcı sürümler korunur; eski desteklenen Form.io şemaları okunur.
  Tasarım artık Form.io veya sürükle-bırak kullanmaz. Önizleme koşulları açıklama olarak
  gösterir; gerçek etkileşim Blazor cevaplayıcıdadır.
- Sunucu alanları ve cevapları yeniden doğrular. Keyfi JavaScript, HTML ve uzak veri yoktur.
- JWT `application_id` ve `sub` kapsamı; X uygulaması Y anketlerini göremez.
- Her kullanıcı bir sürüme bir kez cevap verebilir. Aynı cevap tekrar gönderilirse ilk
  makbuz döner. Katılımcıların cevapları açık taslağın düzenleme revizyonunu değiştirmez.
- Taslak varken yayımdaki sürümü kapatabilirsiniz. Kaydedilmemiş taslak değişiklikleri
  açık formda korunur. Kalıcı olması için taslağı kaydedin.
- Sayfalı rapor ve formül enjeksiyonuna karşı korumalı CSV.

### Soru açıklamaları ve çoklu seçim

[Örnek anket](contracts/choice-limits.schema.json) son 30 günde kullanılan destek
kanallarını sorar. Katılımcı en fazla üç kanal seçebilir. “Ofis” seçilirse hangi
ofise gittiği sorulur. “Hiçbiri” seçilince diğer işaretler ve gizlenen ofis yanıtı
temizlenir. Başka bir kanalı seçmek de “Hiçbiri” işaretini kaldırır.

| Tasarımcıdaki alan | JSON alanı | Kullanım |
|---|---|---|
| Soru açıklaması | `help` | Grup dışındaki sorularda en fazla 2.000 karakterlik düz metin |
| En az ve en çok seçim sayısı | `validate.minSelections`, `validate.maxSelections` | Tam iki seçim için ikisini de `2` yapın |
| Tek başına seçilecek değer | `validate.exclusiveValue` | Örneğin `none\|Hiçbiri` seçeneği için `none` girin |

Seçim kuralları yalnızca `selectboxes` sorularında kullanılır. Sınırlar pozitif tam
sayıdır ve birlikte seçilebilen seçenek sayısını aşamaz. Tek başına seçilen değer
alt sınırdan muaftır. İsteğe bağlı bir soruyu boş bırakmak geçerlidir. Yanıtı zorunlu
kılmak için `required` veya `requiredIf` kullanın.

Mevcut şemalar değişmeden çalışır. Yeni alanları yayımlamadan önce sunucuyu ve
formu açan tüm uygulamaları aynı derlemeye güncelleyin. Eski istemciler tanımadıkları
şema alanlarını reddeder. [Excel şablonu](dotnet/SurveyBuilder.Excel/README.md) artık
sürüm 2 olarak indirilir. Sürüm 1 dosyaları kendi başlıklarıyla içe aktarılabilir.

## .NET doğrulama ve yerel örnek

```sh
dotnet run --project dotnet/Survey.Verify
```

C# doğrulama aracı çekirdek, Excel, kalıcılık, API, MVC ve Blazor testlerini, gerçek HTTP X/Y örneğini,
altı NuGet paketini ve temiz API/Client/MVC/Blazor/WASM publish kontrollerini çalıştırır.
CI bunu Docker olmadan doğrudan .NET 10 SDK üzerinde yürütür. SQL Server CI job'u
ayrıca gerçek migration, concurrency, readiness ve Docker işçisiyle kural yaşam döngüsünü sınar.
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

### Docker'sız üretim (şema doğrulaması)

Merkezi API'de `Survey:RuleRunner=Disabled` seçildiğinde container veya Docker
kurulumu gerekmez. Bu ayar yalnızca yerleşik şema/koşul doğrulaması kullanan
anketler içindir. **Özel C# kaynak kodu içeren anketlerde doğrulama atlanmaz:**
worker çağrısı fail-closed hata döndürür; bu anketler bu modda kullanılamaz.
Bu seçenek güvenilmeyen C# kodu için sandbox değildir ve onu çalıştırmaz.


### Linux Bubblewrap ile Docker'sız özel C# worker (deneysel)

`Survey:RuleRunner=Bubblewrap` ve `Survey:Sandbox:Rootfs` ayarları ile
Linux'ta Docker daemon kullanmadan worker başlatılabilir. Örnek:

```json
{
  "Survey": {
    "RuleRunner": "Bubblewrap",
    "Sandbox": { "Rootfs": "/opt/survey-rule-rootfs", "EnableExperimental": "true" }
  }
}
```

**Ön koşullar:** host'ta `bwrap` binary'si ve etkin unprivileged user namespaces;
mutlak rootfs yolu; rootfs içinde çalışır `/usr/bin/dotnet`,
`/worker/Survey.RuleWorker.dll`, bağımlılıkları ve gerekli runtime kitaplıkları;
`/proc`, `/dev`, `/tmp` mount noktaları. Rootfs yalnızca yöneticinin
yazabildiği, güvenilir, immutable ve minimum içeriğe sahip olmalıdır.
Host dizinleri rootfs'ye eklenmemelidir. Rootfs içinde host secret, SSH anahtarı
veya uygulama konfigürasyonu bulunmamalıdır.

İşçi yeni namespace'lerde, ağ bağlantısı olmadan, salt-okunur rootfs ve
özel /tmp ile çalışır; API zaman ve yanıt boyutu sınırı uygular.
**Bu uygulama henüz güvenlik denetiminden geçmemiştir ve üretim güvenliği
doğrulanmamıştır.** Özellikle kernel exploit tehdidi, kaynak tüketimi,
namespace desteği, rootfs izinleri, seccomp ve cgroup limitleri ayrıca
değerlendirilmelidir. Bwrap kurulumu veya izolasyon başarısızsa çağrı
fail-closed olur. Windows'ta desteklenmez.


**Experimental güvenlik kilidi:** Bubblewrap backend yalnızca
`Survey:Sandbox:EnableExperimental=true` açıkça verildiğinde çalışır.
Bu anahtar güvenliğe ilişkin sertifikasyon değildir. Kernel izolasyonu,
seccomp/cgroup ve adversarial entegrasyon testleri tamamlanana kadar
üretimde güvenilmeyen kodu bu backend'e yönlendirmeyin.

### Deneysel cgroup kontrolü ve güvenlik smoke testi

Bubblewrap modu artık `systemd-run --user --scope` aracılığıyla
`MemoryMax=512M`, `MemorySwapMax=0`, `TasksMax=64` ve
`CPUQuota=100%` özelliklerini ister. Ayrıca
`Survey:Sandbox:SystemdSlice` (örn. `survey-rules.slice`) yapılandırılmalıdır.
Bu yaklaşım yalnızca kullanıcı systemd yöneticisi ve cgroup v2 delegation
mevcutsa çalışır; aksi durumda worker reddedilir. Limitlerin gerçekten
uygulandığı henüz test edilmemiştir. Kullanıcı servis yöneticisi bulunmayan
sunucular için başka bir cgroup kurulum yöntemi gerekecektir.

`bash scripts/test-linux-sandbox.sh` komutu yalnızca temel Linux namespace
ve dosya sistemi görünürlüğü smoke testidir; gerçek RuleWorker, seccomp
ve cgroup sınırlarını doğrulamaz. Bu nedenle üretim onayı yerine geçmez.

## Merkezi API paketini yerelde deneme

```powershell
dotnet pack dotnet/SurveyBuilder.Api -o artifacts/packages
dotnet restore dotnet/samples/Survey.Api.Local --source ./artifacts/packages --source https://api.nuget.org/v3/index.json
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:ConnectionStrings__Survey = "Server=(localdb)\MSSQLLocalDB;Database=SurveyLocalTest;Integrated Security=True;TrustServerCertificate=True"
dotnet run --project dotnet/samples/Survey.Api.Local --no-restore -- --migrate-survey
dotnet run --project dotnet/samples/Survey.Api.Local --no-restore -- --urls https://localhost:7043
```

Bu örnek LocalDB ve geliştirme HTTPS sertifikası gerektirir. Kendi SQL Server bağlantınız için ayrı bir test veritabanı seçin.
Örnek giriş sağlamaz. Üretimde Local şemasını kendi kimlik doğrulamanızla değiştirin.
[Host entegrasyonu](dotnet/HOST-AUTH.md) ve [örnek kayıtlar](dotnet/samples/Survey.Api.Local/Program.cs).
Paket Core ve Persistence kaynaklarını içerir. Bu projelere aynı hostta ayrıca referans vermeyin.
Yayın öncesinde NuGet Trusted Publishing kapsamına SurveyBuilder.Api ve SurveyBuilder.Hosting ekleyin.

## Özelleştirilebilir adresler

MVC'de Survey:Routes altındaki Builder, Platform ve Response varsayılanları sırasıyla
survey-builder, survey-platform ve survey-response değerleridir. Örnek yapılandırma:

```json
{
  "Survey": {
    "Routes": { "Builder": "anket/yonetim", "Platform": "anket/platform", "Response": "anket/cevap" },
    "Hosting": { "Mode": "InProcess", "PathPrefix": "anket/servis" }
  }
}
```

Başında ve sonunda eğik çizgi olmayan, birbirini kapsamayan yollar kullanın.
`Survey:Hosting:PathPrefix` yerel API etkinleştirildiğinde kullanılır. Varsayılan değer `survey-service` olur.
API istemcisinin Survey:BaseAddress değerini API ön ekiyle eşleştirin.
WASM tarafında yalnız herkese açık Response yolunu eşleştirin:

```csharp
builder.Services.Configure<SurveyRoutes>(o =>
    o.Response = builder.Configuration["Survey:Routes:Response"] ?? o.Response);
```

Mevcut AddSurveyBffClient kaydını koruyun. Değişiklikten sonra yeniden başlatın.

## MVC içinde yerel servisler ve Blazor

[Sunucu kurulumu](dotnet/SurveyBuilder.Hosting/README.md). Hosting paketi MVC, Client ve API bağımlılıklarını getirir. Doğrudan servis çağrıları için InProcess kullanın.
