# SurveyBuilder — merkezi anket servisi ve .NET modülleri

Tek merkezi API ve SQL Server üzerinde anket tasarlama, versiyonlama, cevap toplama ve
raporlama. MVC yönetim ekranı, Blazor Server ve WebAssembly cevaplama bileşeni NuGet
paketleriyle farklı uygulamalara eklenir. Tüketici projeler veritabanına bağlanmaz.

**Sürüm: `0.1.0-preview.4`.** Yerel ve CI kontrolleri, gerçek SQL Server ve Chromium
akışları çalıştırıldı. Gerçek kimlik sağlayıcısına/üretim ortamına kurulum ve private
feed yayını yapılmış değildir. Paket kurmak merkezi servis kurulumunun yerine geçmez.

## Mimari ve güvenlik sınırı

- Merkezi API: `dotnet/Survey.Api`; EF Core SQL Server kalıcılığı: `Survey.Persistence`.
- `application_id` ve `sub` doğrulanmış JWT claim'lerinden gelir. İstek gövdesindeki
  uygulama veya kullanıcı kimliği yetki vermez. X uygulaması Y'nin anketlerini göremez.
- `survey.manage`: uygulama yönetimi; `survey.respond`: cevaplama;
  `survey.platform`: uygulama kaydı ve uygulamalar arası merkezi raporlama.
- `SurveyBuilder.Client` HTTP/DTO istemcisidir; EF Core bağımlılığı taşımaz.
- MVC ve Blazor Server merkezi token'ı sunucuda tutar. WebAssembly aynı host'a cookie +
  antiforgery ile bağlanır; merkezi bearer token ve istemci sırrı tarayıcıya aktarılmaz.
- Yetkiler yalnızca UI'da gizlenmez; merkezi API ve veri sorguları tarafından uygulanır.

## NuGet ile entegrasyon

Üç paketi aynı preview sürümünde kullanın. Paketler CI'daki `survey-preview-packages`
artifact'inden veya `artifacts/packages` yerel feed'inden alınır; nuget.org'da yayımlandığı
varsayılmamalıdır. Tüketici projede Python, Node.js, npm, CDN veya JS/CSS dosya kopyalama gerekmez.

| Paket | Kullanım |
| --- | --- |
| `SurveyBuilder.Client` | `AddSurveyClient`, `SurveyClient`, token sağlayıcısı ve DTO'lar |
| `SurveyBuilder.Mvc` | `AddSurveyBuilderMvc`; `/survey-builder`, `/survey-platform` ve `/survey-response` |
| `SurveyBuilder.Blazor` | `SurveyForm`, paketlenmiş Form.io runtime ve JS Interop |

Sunucu host'u kendi kimlik sistemine bağlı **kullanıcıya özgü** `ISurveyAccessTokenProvider`
kaydeder; API adresiyle `AddSurveyClient` çağırır. MVC modülü için static files,
authentication, authorization ve `MapControllers` etkinleştirilir.

Varsayılan MVC yönetim politikası `SurveyAdministrator` rolünü, merkezi konsol ise ayrı
`SurveyPlatformAdministrator` rolünü gerektirir. Host bu politikaları kendi kurallarıyla
değiştirebilir; merkezi JWT izinleri ayrıca kontrol edilir. Platform token'ını normal
uygulama yöneticilerine vermeyin.

```razor
@using SurveyBuilder.Blazor
<SurveyForm SurveyId="@surveyId" OnCompleted="@HandleReceipt" />
```

Blazor Server interaktif render mode kullanır. WebAssembly'de yalnızca aynı host'un
adresine `AddSurveyBffClient` kaydedilir; `ISurveyAccessTokenProvider` tarayıcıda bulunmaz.
Bileşen `ISurveyRespondentClient` üzerinden uygun transport'u kullanır.

Ayrıntılar: [istemci](dotnet/SurveyBuilder.Client/README.md),
[MVC](dotnet/SurveyBuilder.Mvc/README.md), [Blazor ve WASM](dotnet/SurveyBuilder.Blazor/README.md).
Bootstrap stilleri globaldir; tüketici uygulamanın temasıyla birlikte kontrol edilmelidir.

## Anket yetenekleri

- Kısa/uzun metin, tekli/çoklu seçim, ortak açıklama ve şık başına açıklama.
- Yalnızca seçilen şıkta zorunlu açıklama; hizmet geri bildirimi ve etkinlik şablonları.
- Türkçe, desteklenen özelliklerle sınırlandırılmış soru ayarları. Klavyeyle soru ekleme
  ve seçili soruyu düzenleme kontrolleri, görünür odak ve alanla ilişkilendirilmiş hatalar.
- Taslak kaydetme, önizleme, yayınlama, yeni sürüm ve kapatma.
- Her sürümün başlığı/şeması korunur. Yayınlanan sürüm değişmez; yeni yayın eski sürümü kapatır.
- Kullanıcı başına sürüm başına tek cevap. Aynı cevabın tekrarı aynı makbuzu döndürür;
  farklı cevap 409 verir. Önceki başarılı gönderimin makbuzu kapanıştan sonra da alınabilir.
- Cevaplar sunucudaki sürüm şemasıyla doğrulanır. Sadece tarayıcı doğrulamasına güvenilmez.

Koşul örneği: `{ "show": true, "when": "service.selection", "eq": "no" }`.
Kaynak yalnızca daha önce gelen, koşulsuz bir tekli/çoklu seçim sorusu olabilir.
Bilinmeyen kaynak/seçenek, ileri referans, zincir/döngü ve keyfi JavaScript reddedilir.
Görünmeyen alanın cevabı boş/eksik olmalıdır; dolu cevap enjekte edilemez.

`toSurveyContract`, sabitlenmiş Form.io Builder çıktısını dar sunucu sözleşmesine
çevirir; bilinmeyen etkin özellikleri sessizce silmez. Rich text, uzaktan veri ve kullanıcı
kodu bu sözleşmede yoktur. Genel Form.io şemasını doğrudan güvenilir kabul etmeyin.

Sınırlar: 256 KiB şema/cevap JSON'u, 200 bileşen, beş container seviyesi,
soru başına 100 seçenek, metinlerde 10.000 karakter. API request sınırı 300 KiB'dır.

## Sonuçlar

Yönetim ekranındaki sürüm bağlantıları toplam cevap, soru/seçenek sayıları, onarlı
cevap sayfaları ve **görüntülenen sayfanın** CSV çıktısını açar. Payda bilinmeden
cevaplanma yüzdesi üretilmez. Serbest metinler HTML olarak çalıştırılmaz; CSV hücreleri
alıntılanır ve formül başlangıçları etkisizleştirilir.

`/survey-platform` merkezi yöneticiye uygulama → anket → sürüm → sonuç seçimi sağlar.
Bu ekran ayrı rol ve merkezi `survey.platform` izni ister. Uygulama yöneticisinin rapor
uçları her zaman token'ın uygulama kapsamını kullanır.

## Çalıştırma ve doğrulama

Paket üretimi, kaynak koddan .NET derlemesi ve örnek host için yalnızca .NET 8 SDK
(`global.json`) gerekir. JS/CSS/font dosyaları lisanslarıyla `dotnet/vendor` içinde hazırdır.

```sh
dotnet msbuild dotnet/Survey.Pack.proj
```

Üç NuGet paketi `artifacts/packages` içine yazılır. Tüketici projeye örneğin:

```sh
dotnet add package SurveyBuilder.Mvc --version 0.1.0-preview.4 --source /path/to/artifacts/packages
```

API adresi ve host kimlik/token sağlayıcısı yukarıdaki entegrasyon adımlarıyla yapılandırılır.
Merkezi API/SQL Server mimarisi ve uygulama izolasyonu korunur.

İsteğe bağlı geliştirici regresyon paketinin tamamı (JS, HTTP ve tarayıcı testleri)
Node.js 22+ ve Python 3 kullanır; kurulumun, NuGet üretiminin veya çalışmanın bağımlılığı değildir:

```sh
npm ci --ignore-scripts --prefix survey-extensions
python3 scripts/verify-survey.py
```

Betik JS/domain/persistence/API/MVC/Blazor testlerini, gerçek HTTP X/Y örneğini,
üç nupkg üretimini ve temiz Client/MVC/Blazor/WASM paket tüketici derlemelerini çalıştırır.
WASM örneği ayrıca publish edilir. `artifacts/packages` NuGet çıktısını içerir.

CI ayrıca Node.js/Python bulunmayan .NET SDK container içinde paket üretimi ve temiz tüketici publish kontrolü çalıştırır. Diğer job’lar:

1. Test/pack/temiz tüketiciler ve Chromium: MVC oluştur/yayınla → Blazor Server cevapla →
   WASM/BFF tekrar gönder → merkezi rapor → X/Y izolasyonu → sürüm geçmişi.
2. Geçici SQL Server 2022: migration, transaction rollback, eşzamanlı gönderim, kapsam
   ve gerçek HTTP yetkilendirme/readiness kontrolleri.

SQL testleri `SURVEY_TEST_SQLSERVER` verilirse her fixture için rastgele, ayrı bir test
veritabanı oluşturup yalnızca onu siler. Bu değişkeni üretim SQL sunucusuna yönlendirmeyin.
SQLite, bUnit ve JSDOM testleri gerçek SQL/tarayıcı testlerinden ayrı raporlanır.

Test durumu ve kanıtlar: [uygulama planı](planning/IMPLEMENTATION_PLAN.md).

## X/Y örnekleri

```sh
dotnet build dotnet/samples/Survey.SampleHost
ASPNETCORE_ENVIRONMENT=Development dotnet run --project dotnet/samples/Survey.SampleHost
```

- X: `http://127.0.0.1:5091/sample/sign-in`
- Y: `http://127.0.0.1:5092/sample/sign-in`
- Merkezi örnek API: loopback 5090; geçici SQLite ve her çalıştırmada üretilen test JWT anahtarı.

Örnek host yalnızca Development içindir; üretime dağıtılmaz. Oturum açma kısayolu
NuGet modüllerinde yoktur. WASM örneği `WASM_SAMPLE_ROOT=.../artifacts/wasm/wwwroot`
verilirse `/wasm/` altında açılır; URL fragment'i anket kimliğidir.

Statik tasarım demosu `survey-extensions/examples` altında kalır; merkezi backend'in
ve üretim dağıtımının yerine geçmez. Mevcut demo CI/CD workflow'u ayrı çalışır.

## Kurulum ve işletim

[Merkezi servis sözleşmesi](planning/CENTRAL_SERVICE.md) ve
[işletim kılavuzu](planning/OPERATIONS.md) yapılandırma, kimlik, yedekleme, saklama,
health/readiness ve sürüm uyumluluğunu açıklar. API startup sırasında migration uygulamaz.
İdempotent SQL üretimi:

```sh
cd dotnet
dotnet tool restore
dotnet ef migrations script --idempotent --project Survey.Persistence --output survey-storage.sql
```

Script'i inceleyerek ayrı dağıtım hesabıyla uygulayın. Eski veriler
`LEGACY_UNASSIGNED` altında devre dışıdır; gerçek sahiplik belirlenmeden açılmaz.
`SurveyService` doğrudan EF Core factory kullanır; repository veya MediatR katmanı yoktur.
Eşzamanlı değişikliklerde 409 üretilir; istemci mutasyonları körlemesine tekrar denemez.

Gerçek dağıtım için SQL hedefi, kimlik sağlayıcısı, private feed adresi ve yayınlama
kimliği hâlâ gereklidir. CI başarısı üretim kurulumunun tamamlandığı anlamına gelmez.

## Kaynak ve lisans

Form.io.js tabanı: `90732a2192f3cd909574b4bf5292a1bbaa3a0717`; çalışma zamanı `@formio/js 5.7.0`.
Form.io çalışma zamanı sabitlenmiş dağıtım dosyalarıyla `dotnet/vendor` içinde tutulur; kullanılmayan upstream
kaynak/test/build kopyası kaldırıldı. Proje kodu `survey-extensions` ve `dotnet` altındadır.
Orijinal açıklamalar [README.upstream.md](README.upstream.md), MIT bildirimi
[LICENSE.txt](LICENSE.txt) içindedir. UI nupkg'leri Form.io, Bootstrap ve ikon lisanslarını içerir.
Yeni özellikler testlerle commit edilir. Önceki upstream kopyası Git geçmişinde korunur.
Bağımlılık sürümü değiştirilirse şema, renderer, paket ve tarayıcı kontrolleri birlikte çalıştırılır.
