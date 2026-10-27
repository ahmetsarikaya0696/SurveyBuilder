# SurveyBuilder — merkezi anket servisi ve .NET modülleri

Form.io.js üzerine kurulan, ASP.NET MVC yönetim ekranında anket tasarlamak ve
Blazor tarafında aynı JSON şemasıyla cevap toplamak için başlangıç altyapısı.

**Durum: 0.1 istemci prototipi. Üretime hazır bir anket yönetim sistemi değildir.**
.NET versiyon modeli, EF Core kalıcılığı ve cevap kayıt servisi eklendi.
Uygulama kapsamlı HTTP API ve .NET istemcisi eklendi. MVC ve Blazor preview UI paketleri eklendi. Uygulama/sürüm raporları, sayfalı cevaplar ve CSV eklendi. Gerçek tarayıcı/SQL Server doğrulaması ve hedef ortama dağıtım henüz tamamlanmadı.

## Hedef mimari ve geliştirme takibi

Tek merkezi API ve SQL Server; uygulamalar yalnızca NuGet istemcileri/MVC/Blazor UI
üzerinden bağlanır. Tüketici uygulamalara EF Core veya veritabanı erişimi verilmez.
ApplicationId erişim sınırıdır; ApplicationCode yalnızca kullanıcıya görünen sabit koddur.

Kurulum ve token sözleşmesi: [CENTRAL_SERVICE.md](planning/CENTRAL_SERVICE.md).

Kalan task ve subtasklar: [IMPLEMENTATION_PLAN.md](planning/IMPLEMENTATION_PLAN.md).

## Yeni yetenekler (0.1.0-preview.3)

WebAssembly için `AddSurveyBffClient` ve sunucu tarafında `/survey-response` cookie +
antiforgery uçları eklendi. Merkezi bearer token tarayıcıya aktarılmaz. Blazor paketi
ASP.NET Core sunucu framework bağımlılığından çıkarıldı; WASM paket tüketici örneği
`dotnet/samples/WasmPackageConsumer` altında bulunur. Kurulum: [Blazor README](dotnet/SurveyBuilder.Blazor/README.md).


- Yeni anket ekranından hizmet geri bildirimi veya etkinlik şablonu seçilebilir.
- Koşullar yalnızca önceki koşulsuz tekli/çoklu seçim sorusunun bir değerine bağlanır.
  Döngü, ileri referans, bilinmeyen seçenek ve etkin JavaScript reddedilir.
  Gizlenen alan boş/eksik olmalıdır; dolu cevap enjekte edilemez.
- Düzenleme ekranındaki sürüm bağlantıları toplam cevap, soru/seçenek sayıları, onarlı
  cevap sayfaları ve o sayfanın CSV çıktısını açar. CSV tüm anketin toplu dışa aktarımı değildir.
- Merkezi yönetici `/survey-platform` ekranından uygulama → anket → sürüm → sonuç akışını kullanır.
  `SurveyPlatformAdministrator` host rolü ve `survey.platform` merkezi izni gerekir.
  Merkezi yönetici `GET /api/platform/applications/` ile uygulama seçebilir;
  `/{applicationId}/surveys` ve anket/sürüm altındaki `statistics` / `responses` uçları
  yalnızca `survey.platform` iznine açıktır. Uygulama yönetim uçları claim kapsamını korur.
- Kurulum, CI, health, yedekleme ve saklama kılavuzu: [OPERATIONS.md](planning/OPERATIONS.md).

## Kaynak ve bakım yaklaşımı

- Kaynak: https://github.com/formio/formio.js
- İlk geliştirme tabanı: `90732a2192f3cd909574b4bf5292a1bbaa3a0717`.
- GitHub public fork'ları private olamadığından depo bağımsız private kopya olarak içe aktarılır.
- Upstream çekirdeği değiştirilmedi. Yeni kod `survey-extensions/` altında izole edildi.
- Orijinal açıklamalar: [README.upstream.md](README.upstream.md).
- Upstream MIT bildirimi [LICENSE.txt](LICENSE.txt) içinde korunur.
- Demo bağımlılığı `@formio/js` **5.7.0** sürümüne sabitlenir; güncelleme sonrasında testleri yeniden çalıştırın.
- Bu depo için upstream yayınlama/deploy komutlarını çalıştırmayın. Yeni paket `private: true` olarak işaretlidir.

## Çalışan ilk kapsam

- Anket odaklı palet: kısa metin, uzun metin, tekli seçim, çoklu seçim ve seçim + açıklama.
- Seçim + açıklama, yerleşik `container`, `radio`/`selectboxes`, `textarea` bileşenlerine dönüştürülür.
  Böylece MVC ve Blazor tarafında özel bileşen kayıt sürümü uyuşmazlığı oluşmaz.
- Açıklama **ortak ve her zaman görünürdür**; zorunluluk ve karakter sınırı ayarlanabilir.
  Ayrıca şık başına açıklama ve seçilen şıkta zorunlu yorum desteklenir.
- Türkçe palet başlıkları ve temel mesajlar; tüm upstream editörünün çevirisi tamamlanmış değildir.
- Host başına örnek yönetimi; geç tamamlanan yüklemede temizleme, çift mount koruması ve veri kopyalama.
- Tarayıcı örneği: tasarla → önizle → cevap JSON'unu gör.

## Çalıştırma

Node.js 22 veya üzeri ve Python 3 kullanın:

```sh
cd survey-extensions
npm ci --ignore-scripts
npm test
python -m http.server 8080 --bind 127.0.0.1
```

http://localhost:8080/examples/ adresini açın. Örnek internet CDN'i kullanmaz;
Form.io JS/CSS dosyalarını kurulan yerel paketten yükler. Üretimde `node_modules`
klasörünü sunmayın; gerekli sabitlenmiş dosyaları uygulamanın statik dosya derlemesine alın.
Örnek cevapları yalnızca bellekte tutar; sayfa yenilenince veriler kaybolur.

## Şema ve cevap sözleşmesi

```js
import { createChoiceWithComment } from './survey/schema.js';
const question = createChoiceWithComment({
  key: 'service', label: 'Hizmetten memnun musunuz?',
  choices: [{ label: 'Evet', value: 'yes' }, { label: 'Hayır', value: 'no' }],
  multiple: false, required: true, commentRequired: false, maxLength: 2000,
});
```

Tekli seçim cevabı:

```json
{"service":{"selection":"yes","comment":"Hızlı hizmet."}}
```

Çoklu seçimde `selection`, seçenek anahtarlarını boolean değerlerle taşıyan bir nesnedir.
Soru/şık anahtarlarını yayımlandıktan sonra değiştirmeyin; görünen metin ile kalıcı kimliği ayırın.
Aynı kapsamdaki soru anahtarlarının benzersizliği yayınlama sırasında sunucuda denetlenmelidir.

## MVC entegrasyonu

`src/schema.js` ve `src/interop.js` dosyalarını birlikte `wwwroot/survey/` altına alın.
Sabitlenmiş Form.io tarayıcı bundle'ını ve CSS'ini sayfaya ekleyin. Örnek:

```js
import { mountBuilder, getSchema, dispose } from '/survey/interop.js';
await mountBuilder(document.getElementById('builder'), savedSchema);
const schema = await getSchema(document.getElementById('builder'));
// schema, uygulamanızın yetkilendirilmiş ve antiforgery korumalı endpoint'ine gönderilir.
await dispose(document.getElementById('builder'));
```

## Blazor entegrasyonu

Adaptör ES modülüdür; `OnAfterRenderAsync` sonrasında `IJSRuntime` ile import edin:

```csharp
module = await JS.InvokeAsync<IJSObjectReference>("import", "./survey/interop.js");
await module.InvokeAsync<bool>("mountRenderer", hostElement, schema);
var answers = await module.InvokeAsync<JsonElement>("getAnswers", hostElement);
```

`schema` bir JSON nesnesi (`JsonElement` veya DTO) olmalı; JSON içeren string göndermeyin.
Bileşen `IAsyncDisposable` uygulamalı; host kaldırılmadan önce modülün `dispose(hostElement)`
fonksiyonunu, ardından `module.DisposeAsync()` çağırmalı. Server bağlantısı koparsa
`JSDisconnectedException` ele alınmalı. Bu örnek tam Razor Class Library değildir;
.NET derlemesi bu ilk sürümde henüz doğrulanmadı.

`getAnswers` yalnızca veri alır; doğrulama veya kayıt başarısı anlamına gelmez.
API gönderimi, hata gösterimi ve tekrar gönderim kararı uygulamanın sorumluluğundadır.
Adaptör Form.io backend'ine cevap göndermez; JSON şemasını doğrudan render eder.

## .NET 8 yayınlama modeli

`dotnet/Survey.Core` bağımlılıksız domain kütüphanesidir. `SurveyDefinition` tek taslak,
yayımlanan sürümün değişmezliği ve yeni yayın sırasında eski sürümün kapanmasını sağlar.
Başlık ve JSON her versiyonda saklanır; cevaplar versiyon kimliğine bağlanmalıdır.
`Publish` zorunlu bir sunucu şema doğrulayıcısı alır; doğrulama hata verirse durum değişmez.

```sh
dotnet run --project dotnet/Survey.Core.Tests
```

Test yürütücüsü harici test paketi gerektirmez ve başarısızlıkta sıfır olmayan kodla çıkar.
Model `Survey.Persistence` üzerinden EF Core’a bağlandı; testler için aşağıdaki komutu da çalıştırın:

```sh
dotnet run --project dotnet/Survey.Persistence.Tests
```

## Sunucu şema ve cevap sözleşmesi

`SurveyContract.ValidateSchema` ve `ValidateAnswers` eklendi. Yayınlama örneği:

```csharp
survey.Publish(draftId, SurveyContract.ValidateSchema);
// publishedVersion sunucudan yüklenir; istek gövdesinden şema alınmaz.
SurveyContract.ValidateAnswers(publishedVersion.Schema, answers);
```

Desteklenen türler: `textfield`, `textarea`, `radio`, `selectboxes`, `container`.
Zorunluluk, metin uzunluğu, seçenek üyeliği, boolean seçimler, iç içe zorunlu alanlar,
bilinmeyen alanlar ve tekrar eden JSON özellikleri doğrulanır. Sınırlar: 256 KiB JSON,
200 bileşen, beş container seviyesi, soru başına 100 şık ve metinde 10.000 karakter.
API ayrıca JSON parse edilmeden önce request boyutunu ve derinliğini sınırlandırmalıdır.

**Bu dar bir sunucu sözleşmesidir; genel Form.io şema doğrulayıcısı değildir.**
`createChoiceWithComment` çıktısı ortak fixture ile iki dilde test edilir. Ham Form.io
Builder çıktısındaki ek özellikler otomatik kabul edilmez: desteklenmeyen özellikler,
JavaScript, koşullar, rich text ve uzaktan veri ayarları reddedilir. `toSurveyContract` adaptörü sabitlenmiş Builder çıktısını dönüştürür; bilinmeyen etkin
ayarları yoluyla birlikte reddeder. MVC ekranı bu adaptörü kaydetme ve önizleme sırasında kullanır.
Bilinmeyen kuralları sessizce silerek yayınlamayın; anketin anlamını değiştirebilir.
Cevap metinlerini HTML olarak render etmeyin; çıktı encoding host uygulamanın sorumluluğudur.

## EF Core kalıcılığı ve cevap kaydı

`SurveyService`, `IDbContextFactory<SurveyDbContext>` kullanır; repository katmanı yoktur.
Host, factory’yi `UseSqlServer(connectionString)` ile kaydeder. Her komut yeni context
ve tek `SaveChangesAsync` kullanır; ilişkisel transaction tüm değişiklikleri birlikte kaydeder.

- `CreateAsync`, `EditDraftAsync`, `PublishAsync`, `StartRevisionAsync`, `CloseAsync`, `GetAsync` hazır.
- Yönetim komutlarına `StoredSurvey.Revision` geri gönderilir. Eski token veya kayıt sırasında
  yarışan değişiklik `DbUpdateConcurrencyException` üretir; host bunu 409’a çevirmelidir.
- `SubmitAsync` şemayı veritabanındaki sürümden yükler ve cevapları doğrular. İstemciden şema almaz.
- Politika: **kullanıcı başına, sürüm başına tek cevap**. Aynı JSON cevabının tekrarı aynı makbuzu
  döndürür; farklı cevap reddedilir. Kapanış sonrasında da önceki başarılı gönderimin makbuzu alınabilir.
- Cevap eklenmesi de anket concurrency token’ını değiştirir. Kapanışla yarışan kayıt atomik olarak
  geri alınır. Bu tercih aynı ankete yoğun eşzamanlı gönderimde çakışma yaratabilir; host kontrollü
  tekrar denemeli. Çift gönderim yarışında benzersiz indeks de `DbUpdateException` üretebilir.
- `subjectId` yalnızca sunucunun doğruladığı kimlikten gelmelidir. Anket erişim kontrolü host’a aittir.
  SQL Server’da kimlik karşılaştırması binary collation kullanır; baş/son boşluk kabul edilmez.

Testler gerçek SQLite ilişkisel veritabanında çalışır; EF InMemory kullanılmaz. SQL Server DDL
üretimi ayrıca doğrulanır; canlı SQL Server bağlantısıyla migration/transaction testi henüz yapılmadı.
Veritabanı tablolarına doğrudan yazma bu servis kurallarını atlayabilir; uygulama yazımları servis üzerinden yürütülmelidir.

## SQL Server migration

İlk migration ve model snapshot `dotnet/Survey.Persistence/Migrations` altında tutulur.
Aşağıdaki komutlar SQL Server’a bağlanmadan idempotent dağıtım script’i üretir:

```sh
cd dotnet
dotnet tool restore
dotnet ef migrations script --idempotent --project Survey.Persistence --output survey-storage.sql
```

Script’i inceleyip hedef veritabanına kendi dağıtım sürecinizle uygulayın. `EnsureCreated`
yalnızca geçici SQLite test veritabanında kullanılır; production migration yerine kullanılmaz.
`SurveyDesignTimeFactory`, bağlantı gerektiğinde `SURVEY_SQL_CONNECTION` ortam değişkenini okur.
Üretim parolalarını kaynak koda veya komut geçmişine yazmayın. Migration’ın `Down` işlemi
cevap tablolarını siler; üretim geri alma işlemi veri yedeği ve ayrı değerlendirme gerektirir.

## Üretim öncesi zorunlu sonraki işler

1. **Kalıcılık doğrulaması:** EF Core eşlemesi ve cevap servisi tamamlandı; SQL Server üzerinde migration ve eşzamanlılık testi yapılmalı.
2. **Şema entegrasyonu:** tamamlanan dar sunucu sözleşmesini Builder kaydetme/yayınlama akışına bağlama; desteklenmeyen ayarları yöneticiye gösterme.
3. **Cevap entegrasyonu:** tamamlanan doğrulayıcıyı sunucudan yüklenen versiyonla kayıt endpoint’ine bağlama. Koşullu sorular henüz desteklenmez.
4. **Erişim:** yönetici yetkisi, anket erişim politikası, cookie kullanılıyorsa antiforgery,
   cevap sahibini sunucu oturumundan belirleme; servisteki tekrar gönderim kontrolünü HTTP hata/tekrar deneme akışına bağlama.
5. **Entegrasyon:** gerçek MVC kaydetme endpoint'i ve .NET 8 Blazor örneği; tarayıcı uçtan uca testleri.
6. Şık başına açıklama, koşullu sorular, tam Türkçe çeviri ve erişilebilirlik doğrulaması.

Paletten veya editörden ayar gizlemek bir güvenlik sınırı değildir. Form.io genel amaçlı
motor olarak kod/uzak veri çalıştırabilen özellikler içerir; güvenilmeyen şemaları bu
prototipe doğrudan vermeyin. Özellikle `getAnswers` çıktısına istemci doğrulaması yapıldı
varsayımıyla güvenmeyin.

## Test ve commit yaklaşımı

`survey-extensions` kendi test komutuna sahiptir; kök upstream test komutuna eklenmedi.
JavaScript testleri, sabitlenmiş Form.io tarayıcı bundle’ını JSDOM içinde yükleyerek builder ve renderer
entegrasyonunu da doğrular. Gerçek tarayıcı görsel/uçtan uca testleri henüz çalıştırılmadı.
.NET domain testleri yukarıdaki komutla ayrı çalıştırılır.
Bağımsız builder, Form.io proje ID’si olmadığında `Missing projectId` uyarısı verebilir;
bu prototipte Form.io backend projesi kullanılmaz.
Node testleri şema sözleşmesini, değişebilir veri izolasyonunu ve async yaşam döngüsünü sınar.
Her özellik, testleriyle aynı atomik commit içinde tutulur. Public API davranışı JSDoc
ile; gelecekte eklenecek C# API'leri XML `summary` ile açıklanmalıdır. Yorumlar kodun
ne yaptığını tekrarlamak yerine nedenlerini ve yaşam döngüsü sınırlarını anlatır.

Upstream çekirdeği değişirse onun test/lint/type-check ve etkilenen bağımlı paket testleri
ayrıca çalıştırılmalıdır. Bu repo kopyası upstream monorepo'daki tüm bağımlı paketleri içermez.

## UI paketleri ve yerel X/Y örneği

- `SurveyBuilder.Mvc`: `AddSurveyBuilderMvc()`; `/survey-builder` yönetim ekranı.
- `SurveyBuilder.Blazor`: `<SurveyForm SurveyId="@id" OnCompleted="@callback" />`.
- Her iki paket JS, Form.io, Bootstrap ve ikon/font dosyalarını içerir. Tüketici projede npm/CDN gerekmez.
- Bootstrap stilleri globaldir; host temasına etkisi entegrasyonda değerlendirilmelidir.
- `dotnet/samples/UiPackageConsumer` yalnızca PackageReference kullanır.
- `dotnet/samples/Survey.SampleHost` merkezi API + X/Y tüketicilerini loopback üzerinde başlatır;
  **yalnızca Development ortamı içindir, üretime dağıtılmamalıdır.**

```sh
npm ci --ignore-scripts --prefix survey-extensions
dotnet build dotnet/samples/Survey.SampleHost
python scripts/smoke-central-sample.py
dotnet run --project dotnet/Survey.Ui.Tests
dotnet run --project dotnet/Survey.Blazor.Tests
```

Örneği elle açmak için `ASPNETCORE_ENVIRONMENT=Development` ile SampleHost'u çalıştırın.
X: `http://127.0.0.1:5091/sample/sign-in`, Y: `http://127.0.0.1:5092/sample/sign-in`.
Oturum açma kısayolu ve geçici JWT anahtarı yalnızca örnek host'tadır; NuGet modüllerine dahil değildir.
Merkezi örnek servis SQLite kullanır. `smoke-central-sample.py`, HTTP zincirini doğrular;
gerçek tarayıcı etkileşiminin veya SQL Server testinin yerine geçmez.
