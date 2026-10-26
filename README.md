# SurveyBuilder — MVC + Blazor anket altyapısı

Form.io.js üzerine kurulan, ASP.NET MVC yönetim ekranında anket tasarlamak ve
Blazor tarafında aynı JSON şemasıyla cevap toplamak için başlangıç altyapısı.

**Durum: 0.1 istemci prototipi. Üretime hazır bir anket yönetim sistemi değildir.**
.NET versiyon yaşam döngüsü modeli eklendi. API, veritabanı, yetkilendirme ve raporlama henüz uygulanmadı.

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
  Şık başına açıklama ve koşullu zorunluluk sonraki kapsamdır.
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
Bu model henüz EF Core'a bağlanmadı. Veritabanı entegrasyonu; transaction, optimistic
concurrency, cevap tablosu ve benzersiz gönderim kısıtlarını ayrıca uygulamalıdır.

## Üretim öncesi zorunlu sonraki işler

1. **Kalıcılık:** tamamlanan yayınlama modelinin EF Core eşlemesi, `AnketCevap`, transaction ve concurrency kontrolü.
2. **Şema doğrulama:** izin verilen bileşen/özellik listesi, boyut/derinlik sınırları,
   benzersiz anahtarlar; custom JavaScript, uzaktan veri kaynakları, HTML ve URL davranışlarını sınırlama.
3. **Cevap doğrulama:** kullanıcıdan gelen şemayı kabul etmeyin; versiyonu sunucudan yükleyip
   tip, seçenek üyeliği, zorunluluk, uzunluk ve görünürlük kurallarını doğrulayın.
4. **Erişim:** yönetici yetkisi, anket erişim politikası, cookie kullanılıyorsa antiforgery,
   cevap sahibini sunucu oturumundan belirleme ve idempotency/benzersiz kayıt kontrolü.
5. **Entegrasyon:** gerçek MVC kaydetme endpoint'i ve .NET 8 Blazor örneği; tarayıcı uçtan uca testleri.
6. Şık başına açıklama, koşullu sorular, tam Türkçe çeviri ve erişilebilirlik doğrulaması.

Paletten veya editörden ayar gizlemek bir güvenlik sınırı değildir. Form.io genel amaçlı
motor olarak kod/uzak veri çalıştırabilen özellikler içerir; güvenilmeyen şemaları bu
prototipe doğrudan vermeyin. Özellikle `getAnswers` çıktısına istemci doğrulaması yapıldı
varsayımıyla güvenmeyin.

## Test ve commit yaklaşımı

`survey-extensions` kendi test komutuna sahiptir; kök upstream test komutuna eklenmedi.
Dokuz test, sabitlenmiş Form.io tarayıcı bundle’ını JSDOM içinde yükleyerek builder ve renderer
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
