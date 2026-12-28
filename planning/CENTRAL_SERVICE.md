# Merkezi servisin kurulumu ve modül kullanımı

## Sınırlar

`Remote` modunda `SurveyBuilder.Client` merkezi API ile HTTP üzerinden haberleşir.
SQL bağlantısını merkezi servis kullanır. `InProcess` modunda bu sorumluluk
servisleri çalıştıran sunucuya geçer. Her iki modda da `SurveyDbContext` ve
migration geçmişi host uygulamanın veri modelinden bağımsızdır.
`ApplicationScope` yalnızca doğrulanmış sunucu kimliğinden oluşturulur.

## Merkezi API

`dotnet/Survey.Api` .NET 10 kullanır. Sunucuda aşağıdaki ayarları yapılandırın.

- `ConnectionStrings:Survey` merkezi SQL Server bağlantısını tanımlar.
- `Authentication:Authority` OIDC/JWT sağlayıcısının HTTPS adresidir.
- `Authentication:Audience` merkezi API'nin beklediği audience değeridir.

Secret değerleri host secret store veya ortam değişkenleriyle sağlayın. Örneğin .NET
ortam değişkeni adları `ConnectionStrings__Survey`, `Authentication__Authority`,
`Authentication__Audience` şeklindedir. Kaynakta varsayılan üretim kimlik bilgisi yoktur.
API kendi token'ını üretmez. Kimlik sağlayıcınızda claim eşlemesini yapın.

```sh
cd dotnet
dotnet tool restore
dotnet ef migrations script --idempotent --project Survey.Persistence --output survey-storage.sql
dotnet run --project Survey.Api
```

Betikle oluşturulan SQL'i inceleyerek hedef SQL Server'a uygulayın. API başlangıcında otomatik migration yoktur.
Canlı SQL Server ve gerçek identity provider entegrasyonu bu çalışma ortamında doğrulanmadı.

## Token sözleşmesi

| Claim | Anlamı |
|---|---|
| `permission=survey.platform` | Uygulama kaydetme ve seçilen uygulamanın sürümlerini, istatistiklerini ve yanıtlarını okuma |
| `permission=survey.manage` | Token'ın uygulamasındaki anketleri yönetme |
| `permission=survey.rules` | Token'ın uygulamasında kuralları okuma, sınama ve taslakta değiştirme |
| `permission=survey.respond` | Katılımcının erişebildiği sürümleri listeleme ve yanıtlama |
| `application_id` | Yönetim, kural editörü ve cevaplamada tek bir kayıtlı uygulama GUID'si |
| `sub` | Yanıt verirken ve atama oluşturup geri alırken tek bir doğrulanmış kullanıcı kimliği |
| `tenant_id` | İsteğe bağlı kiracı sınırı. Eksikse yalnızca kiracısız anketler görünür |
| `organization_id` | İsteğe bağlı kurum kimliği. Kurum atamasına erişim için gereklidir |

Platform yöneticisi `POST /api/applications` ile `{"code":"X","name":"X Uygulaması"}`
kaydeder. Dönen GUID identity provider tarafında ilgili uygulamanın claim'ine bağlanır.
Sistem uygulama kodunu büyük harfe çevirip benzersizliğini doğrular. Kod erişim yetkisi sağlamaz.
İstek gövdesindeki ApplicationId/SubjectId erişimi değiştiremez.
Platform yöneticisi `/api/platform/applications` altında uygulama seçerek o uygulamanın
cevaplarını okuyabilir. Bu nedenle `survey.platform` iznini yalnızca uygulamalar arası
raporlama yetkisi olan kişilere verin. Yönetim ve kural uçları ayrı izin ve uygulama
kapsamı gerektirir. Platform raporlarında seçilen uygulama değişse bile oturumun
kiracı sınırı korunur.

## Sürüme erişim verme

1. Yönetici, ilgili uygulama ve kiracı bağlamında sürümü oluşturur.
2. Yönetici `POST /api/management/surveys/{id}/versions/{versionId}/assignments/`
   adresine örneğin `{"userId":"demo-user"}` veya `{"organizationId":"demo-org"}`
   gönderir. Her istekte tek bir alıcı belirtin. Süre sınırı gerekiyorsa
   `expiresAtUtc` alanında gelecekteki bir UTC zamanı gönderin.
3. Sürüm yayımlandığında katılımcı `GET /api/surveys/` ile erişebildiği anketleri
   bulur. Kullanıcı ataması `sub`, kurum ataması `organization_id` ile eşleşir.
   Kurum atamasında her kullanıcı kendi yanıtını verir.
4. Yeni sürüm için atamaları ayrıca oluşturun. Süresi geçen veya geri alınan
   atama erişim sağlamaz. Aynı kullanıcıya başka bir geçerli atama üzerinden
   erişim verilmiş olabilir.

Varsayılan `Survey:AllowUnassigned=false` ayarıyla ataması olmayan sürümlere
katılımcılar erişemez. Geçiş uyumluluğu için bu ayar açılırsa yalnızca kiracısız
ve hiçbir zaman atama yapılmamış sürümlere aynı uygulamadaki yetkili katılımcılar
erişebilir. Bu ayar sunucu genelinde etkilidir. Yeni kurulumlarda kapalı tutun.

## API yolları

| İşlem | Yol | İzin |
|---|---|---|
| Liste / oluştur | `GET / POST /api/management/surveys/` | manage |
| Yönetim geçmişi | `GET /api/management/surveys/{id}` | manage |
| Taslak düzenle | `PUT /api/management/surveys/{id}/versions/{versionId}` | manage |
| Yeni taslak | `POST /api/management/surveys/{id}/versions` | manage |
| Yayınla / kapat | `POST /api/management/surveys/{id}/versions/{versionId}/publish` veya `/close` | manage |
| Atamaları listele / oluştur | `GET / POST /api/management/surveys/{id}/versions/{versionId}/assignments/` | manage |
| Atamayı geri al | `DELETE /api/management/surveys/{id}/versions/{versionId}/assignments/{assignmentId}` | manage |
| İstatistik / yanıtlar / CSV | `GET /api/management/surveys/{id}/versions/{versionId}/statistics`, `/responses` veya `/responses.csv` | manage |
| Kural belgesini oku / taslağa kaydet | `GET / PUT /api/developer/surveys/{id}/versions/{versionId}/rules/` | rules |
| Kuralı derle veya örnekle sına | `POST /api/developer/surveys/{id}/versions/{versionId}/rules/check` | rules |
| Uygulama listesi | `GET /api/platform/applications/` | platform |
| Uygulama raporları | `GET /api/platform/applications/{applicationId}/surveys/{id}/versions/{versionId}/statistics` veya `/responses` | platform |
| Erişilebilir anketler | `GET /api/surveys/` | respond |
| Yayındaki sürüm | `GET /api/surveys/{id}` | respond |
| Taslağı oku / adımı kaydet | `GET / PUT /api/surveys/{id}/versions/{versionId}/progress` | respond |
| Belge yükle | `POST /api/surveys/{id}/versions/{versionId}/files/{questionKey}` | respond |
| Belge indir / bağlı olmayan belgeyi sil | `GET / DELETE /api/surveys/{id}/versions/{versionId}/files/{fileId}` | respond |
| Cevap | `POST /api/surveys/{id}/versions/{versionId}/responses` | respond |
| Kendi tamamlanmış yanıtını oku | `GET /api/surveys/{id}/versions/{versionId}/mine` | respond |

Yönetim ve kural değişiklikleri anketin son `revision` GUID'sini taşır. Katılımcı
taslağının ayrı bir `revision` değeri vardır. Adımı kaydederken `step` (sıfırdan
başlar), `pageSize`, yanıtların tamamını içeren `answers` ve `revision` gönderin.
İlk kayıtta `revision` değeri `null` olmalıdır. Sonraki kayıtlarda ve son gönderimde sunucunun
döndürdüğü son taslak revizyonunu kullanın. Adımlı şemalarda `nextKey` değeri
`$complete` olduğunda kaydedilmiş yanıtları gönderin. Eski tek sayfalı şemalarda
taslak yoksa `{"answers":{}}` biçiminde doğrudan gönderim geçerlidir.
Aynı kullanıcı aynı kapsamda aynı sürüme aynı cevabı tekrar gönderirse ilk makbuzu alır.
Farklı bir cevap gönderirse 409 döner.
Anket listesinde `skip >= 0` ve `take=1..100` kullanılır. Varsayılan sayfa boyutu 25,
cevap listesinde ise en fazla 10'dur.
Başka uygulamanın veya kiracının kaydı ile atama kapsamı dışındaki kayıtlar 404,
eksik izin 403, giriş yoksa 401, geçersiz istek 400 ve eşzamanlı değişiklik 409 döner.
300 KiB üzeri JSON isteklerinde 413 döner. Şema ve cevap başına ayrıca 256 KiB ve
JSON derinlik sınırları uygulanır. [Belge yükleme](ATTACHMENTS.md) için üst sınır 5 MiB'dir.
Adım atlandığında veya kural doğrulaması başarısız olduğunda 422, kural işçisine
erişilemediğinde 503 döner.

## Eski verinin sahipliği

ApplicationOwnership migration'ı eski anketleri `LEGACY_UNASSIGNED` adlı **kapalı**
uygulamaya bağlar. Hiçbir uygulama bu anketlere otomatik erişemez. Operatör, yedek alıp
sahipliği doğruladıktan sonra her eski anketin ApplicationId'sini kayıtlı doğru uygulamaya
atamalıdır. Legacy kaydını topluca açmak sahiplik tespitinin yerine geçmez.

## NuGet istemcisi

```sh
dotnet pack dotnet/SurveyBuilder.Client -o ./packages
```

`dotnet/samples/PackageConsumer` örneği ProjectReference içermez. `SurveyBuilder.Client`
paketini yerel veya private feed'den alır. Üretim feed'ine yayınlama henüz yapılmadı.
İstemci kullanımı paketin README'sinde açıklanır. Token sağlayıcısı her HTTP isteğinde
çağrılır. Yazma işlemleri otomatik olarak tekrarlanmaz. Ortak kullanıcı token'ı yoktur.

## Kontroller

```sh
dotnet run --project dotnet/Survey.Core.Tests
dotnet run --project dotnet/Survey.Persistence.Tests
dotnet run --project dotnet/Survey.Api.Tests
dotnet run --project dotnet/Survey.Verify
```

HTTP testleri TestServer üzerinde gerçek endpoint/authorization/JSON pipeline'ını ve
NuGet istemci kodunu kullanır. Kimlik doğrulama yalnızca test projesindeki test scheme'iyle
sağlanır. Üretim host'unda bu scheme bulunmaz. SQLite testleri SQL Server'ın canlı testini
ve identity provider'dan alınan gerçek token doğrulamasını ikame etmez.
