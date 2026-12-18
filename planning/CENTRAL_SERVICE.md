# Merkezi servisin kurulumu ve modül kullanımı

## Sınırlar

Survey.Core / Survey.Persistence yalnızca merkezi backend'e aittir. Uygulamalar SQL
bağlantısı almaz. SurveyBuilder.Client merkezle HTTP üzerinden haberleşir.
`ApplicationScope` yalnızca doğrulanmış sunucu kimliğinden oluşturulur; kodun public
constructor'ı bir authentication mekanizması değildir.

## Merkezi API

.NET 8 host: `dotnet/Survey.Api`. Konfigürasyon anahtarları:

- `ConnectionStrings:Survey`: merkezi SQL Server bağlantısı.
- `Authentication:Authority`: HTTPS OIDC/JWT authority adresi.
- `Authentication:Audience`: merkezi API audience değeri.

Secret değerleri host secret store veya ortam değişkenleriyle sağlayın. Örneğin .NET
ortam değişkeni adları `ConnectionStrings__Survey`, `Authentication__Authority`,
`Authentication__Audience` şeklindedir. Kaynakta varsayılan üretim kimlik bilgisi yoktur.
API kendi token'ını üretmez; gerçek kimlik sağlayıcınızda claim eşlemesi yapılmalıdır.

```sh
cd dotnet
dotnet tool restore
dotnet ef migrations script --idempotent --project Survey.Persistence --output survey-storage.sql
dotnet run --project Survey.Api
```

Script'i inceleyerek hedef SQL Server'a uygulayın; API başlangıcında otomatik migration yoktur.
Canlı SQL Server ve gerçek identity provider entegrasyonu bu çalışma ortamında doğrulanmadı.

## Token sözleşmesi

| Claim | Anlamı |
|---|---|
| `permission=survey.platform` | Uygulama kaydetme ve seçilen uygulamanın sürümlerini, istatistiklerini ve yanıtlarını okuma |
| `permission=survey.manage` | Token'ın uygulamasındaki anketleri yönetme |
| `permission=survey.rules` | Token'ın uygulamasında kuralları okuma, sınama ve taslakta değiştirme |
| `permission=survey.respond` | Token'ın uygulamasında anket cevaplama |
| `application_id` | Yönetim, kural editörü ve cevaplamada tek bir kayıtlı uygulama GUID'si |
| `sub` | Cevaplamada tek bir doğrulanmış kullanıcı kimliği |

Platform yöneticisi `POST /api/applications` ile `{code:"X",name:"X Uygulaması"}`
kaydeder. Dönen GUID identity provider tarafında ilgili uygulamanın claim'ine bağlanır.
Code büyük harfe normalize edilir ve benzersizdir; kimlik doğrulama yerine kullanılmaz.
İstek gövdesindeki ApplicationId/SubjectId erişimi değiştiremez.
Platform yöneticisi `/api/platform/applications` altında uygulama seçerek o uygulamanın
cevaplarını okuyabilir. Bu nedenle `survey.platform` iznini yalnızca uygulamalar arası
raporlama yetkisi olan kişilere verin. Yönetim ve kural uçları ayrı izin ve uygulama
kapsamı gerektirir.

## API yolları

| İşlem | Yol | İzin |
|---|---|---|
| Liste / oluştur | `GET / POST /api/management/surveys/` | manage |
| Yönetim geçmişi | `GET /api/management/surveys/{id}` | manage |
| Taslak düzenle | `PUT /api/management/surveys/{id}/versions/{versionId}` | manage |
| Yeni taslak | `POST /api/management/surveys/{id}/versions` | manage |
| Yayınla / kapat | `POST /api/management/surveys/{id}/versions/{versionId}/publish` veya `/close` | manage |
| İstatistik / yanıtlar / CSV | `GET /api/management/surveys/{id}/versions/{versionId}/statistics`, `/responses` veya `/responses.csv` | manage |
| Kural belgesini oku / taslağa kaydet | `GET / PUT /api/developer/surveys/{id}/versions/{versionId}/rules/` | rules |
| Kuralı derle veya örnekle sına | `POST /api/developer/surveys/{id}/versions/{versionId}/rules/check` | rules |
| Uygulama listesi | `GET /api/platform/applications/` | platform |
| Uygulama raporları | `GET /api/platform/applications/{applicationId}/surveys/{id}/versions/{versionId}/statistics` veya `/responses` | platform |
| Yayındaki sürüm | `GET /api/surveys/{id}` | respond |
| Cevap | `POST /api/surveys/{id}/versions/{versionId}/responses` | respond |

Yönetim ve kural değişiklikleri son `revision` GUID'sini taşır. Cevap kaydı bu değeri
değiştirmez. Cevap gövdesi `{"answers":{}}` biçimindedir. Aynı kullanıcı aynı sürüme
aynı cevabı tekrar gönderirse ilk makbuzu alır. Farklı bir cevap gönderirse 409 döner.
Anket listesinde `skip >= 0` ve `take=1..100` kullanılır. Varsayılan sayfa boyutu 25,
cevap listesinde ise en fazla 10'dur.
Başka uygulamanın kaydı 404, eksik/yanlış izin 403, giriş yoksa 401, doğrulama 400,
eşzamanlı değişiklik 409, 300 KiB üstü HTTP gövdesi 413 döner. Özel kuralın reddettiği
cevap veya yayım sırasında derlenemeyen kural için 422, kural işçisine erişilemediğinde
503 döner. Şema/cevap başına
256 KiB ve JSON derinlik sınırları ayrıca uygulanır. Hata mesajları token/DB bilgisi içermez.

## Eski verinin sahipliği

ApplicationOwnership migration'ı eski anketleri `LEGACY_UNASSIGNED` adlı **kapalı**
uygulamaya bağlar. Hiçbir uygulama bu anketlere otomatik erişemez. Operatör, yedek alıp
sahipliği doğruladıktan sonra her eski anketin ApplicationId'sini kayıtlı doğru uygulamaya
atamalıdır. Legacy kaydını topluca açmak sahiplik tespitinin yerine geçmez.

## NuGet istemcisi

```sh
dotnet pack dotnet/SurveyBuilder.Client -o ./packages
```

`dotnet/samples/PackageConsumer` örneği ProjectReference içermez; `SurveyBuilder.Client`
paketini yerel veya private feed'den alır. Üretim feed'ine yayınlama henüz yapılmadı.
İstemci kullanımı paketin README'sinde açıklanır. Token sağlayıcısı her HTTP isteğinde
çağrılır; mutation'lara otomatik retry veya varsayılan ortak kullanıcı token'ı yoktur.

## Kontroller

```sh
dotnet run --project dotnet/Survey.Core.Tests
dotnet run --project dotnet/Survey.Persistence.Tests
dotnet run --project dotnet/Survey.Api.Tests
dotnet run --project dotnet/Survey.Verify
```

HTTP testleri TestServer üzerinde gerçek endpoint/authorization/JSON pipeline'ını ve
NuGet istemci kodunu kullanır. Kimlik doğrulama yalnızca test projesindeki test scheme'iyle
sağlanır; üretim host'unda bu scheme bulunmaz. SQLite testleri SQL Server'ın canlı testini
ve identity provider'dan alınan gerçek token doğrulamasını ikame etmez.
