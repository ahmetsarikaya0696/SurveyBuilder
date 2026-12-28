# Adımlı anketi mevcut uygulamaya bağlama

## Hangi projeye ne eklenir?

| Proje | Kayıt | Sorumluluk |
| --- | --- | --- |
| Merkezi API | `SurveyApiHost.Create` veya `AddSurveyApi(configuration)` | Kimliği doğrular, erişim ve adım sırasını denetler, yanıtı saklar. |
| Uzak API kullanan MVC veya BFF | `AddSurveyIntegration(configuration)` | Yönetim paneli, aynı kaynaklı katılımcı uçları ve merkezi API için kullanıcıya bağlı token. |
| Tek süreçli MVC | `AddSurveyModule(configuration)` ve `await app.MapHostedSurveysAsync()` | `Survey:Hosting:Mode=InProcess` ile aynı işlemleri yerel servislerde çalıştırır. |
| WebAssembly | `AddSurveyBffClient(new Uri(builder.HostEnvironment.BaseAddress))` | Aynı kaynaklı oturumu kullanır. API token'ı ve SQL bağlantısı sunucuda kalır. |
| İsteğe bağlı Excel | MVC uygulamasında `AddSurveyBuilderExcel()` | Tanım şablonu, önizleme, yeni taslak ve dışa aktarma. |

Uzak MVC kurulumu için [ana örneğe](../README.md), iki mod arasında geçiş için
[Hosting kılavuzuna](../dotnet/SurveyBuilder.Hosting/README.md) bakın. Aynı host'ta
`AddSurveyIntegration` ve `AddSurveyModule` kayıtlarından birini seçin.
Bağımsız merkezi API çok uygulamalı kurulumlar için önerilir. `Remote` seçildiğinde
`Survey:BaseAddress` merkezi API'nin HTTPS adresidir.

## Kurulum ve geçiş sırası

1. SurveyBuilder'a ayrı bir SQL Server veritabanı ve `ConnectionStrings:Survey` sağlayın.
   Host'un EF modeline tablo eklemeyin. Önce yedeği ve hedef veritabanını doğrulayın.
   Bu dalda `ResponseDrafts` sonrasındaki değişiklik `TenantAssignmentsAndAttachments` migration'ıdır.
   Aşağıdaki komut, depodaki `dotnet` dizininde çalıştırıldığında incelemek için SQL üretir.

   ```sh
   dotnet tool restore
   dotnet ef migrations script --idempotent --project Survey.Persistence --context SurveyDbContext --output survey-storage.sql
   ```

2. [Geçiş kılavuzundaki](OPERATIONS.md) kimlik eşlemelerini doğrulayın.
   Uygulama kimliği kayıtlı bir GUID'dir. Kullanıcı, kiracı ve kurum kimliklerini
   doğrulanmış sunucu kimliğinden alın. Sayısal kurum kimliğini metin olarak koruyun.
   `TenantId=null` sadece kiracısız anketlere erişir. Farklı bir kurum kimliğiyle
   aynı kullanıcıya ait eski bir taslak veya yanıt okunamaz.
3. [Merkezi API izinlerini](CENTRAL_SERVICE.md) tanımlayın. MVC yöneticisine
   `SurveyAdministrator` rolü ve API'de `survey.manage`, katılımcıya
   `survey.respond` verin. Bir sürümü yayımlamadan önce **Atamalar** ekranında
   kullanıcıyı veya kurumu ekleyin. Her yeni sürüm kendi atamalarını kullanır.
   Kurum ataması erişimi kurum üyelerine açar. Her kullanıcının sürüm başına tek
   yanıtı vardır. Aynı kullanıcı ikinci bir kurum bağlamında ikinci yanıt oluşturamaz.
4. [Belge alanı](ATTACHMENTS.md) için özel depolama dizinini ve tarama adaptörünü kurun.
   Tarama gerektiğinde sağlayıcı yoksa yükleme 503 döner. [Excel paketi](../dotnet/SurveyBuilder.Excel/README.md)
   yalnızca yönetim uygulamasında gerekir. Tanım aktarımı atamaları veya yanıtları taşımaz.

## Örnek akış

[Üç adımlı örnek tanım](../contracts/stepped-review.schema.json) ile önce tarihleri alın.
Bitiş tarihi başlangıç tarihinden önce olamaz. İkinci adımda süreyi ve belge bulunup
bulunmadığını sorun. “Hayır” seçildiğinde kullanıcı doğrudan önizlemeye geçer.
Geri dönüp “Evet” seçerse bir belge yüklemeden tamamlayamaz.

- Adımlar üst düzey soruları sırayla ve birer kez kapsar. `container` aynı adımda kalan
  bir bölüm tanımlar. Önceki bir seçimle görünürlük ve zorunluluk belirlenebilir.
  Önceki sayı veya tarih alanıyla karşılaştırma yapılabilir. Yönetici kuralları formdan tanımlar. [Sunucuya özel kurallar](RULE_EXTENSIONS.md) için geliştirici desteği gerekir.
- Sunucu her adım sonunda son yanıtları, sıradaki anahtarı ve yeni `Revision` değerini
  mevcut `SurveyResponseDrafts` satırına atomik kaydeder. Adım geçmişi tutulmaz.
  Önceki adımı düzenlemek sonraki adımların tamamlanma durumunu yeniden hesaplatır.
  Adım atlama 422, eski revizyonla kayıt 409 döner. İstemci güncel taslağı okuyup
  kullanıcıya göstermelidir. Son adımda kaydedilen yanıtlar gönderilmelidir.
- Adım tanımı olmayan mevcut formlarda doğrudan gönderim korunur.
  Atama ve kiracı denetimleri bu formlarda da uygulanır. Yayımlanmış sürümü düzenlemek
  için yeni taslak açın. Eski yanıtlar özgün sürümün sorularıyla görüntülenir.

## Arayüz

MVC host'unun mevcut layout dosyasına ve CSS sınıflarına bağlanmak için örnek ayarları
kendi temanızla eşleştirin.

```json
{
  "Survey": {
    "Ui": {
      "ThemeMode": "Host",
      "LayoutPath": "~/Views/Shared/_Layout.cshtml",
      "Classes": { "Input": "form-control", "PrimaryButton": "btn btn-primary" }
    }
  }
}
```

Blazor tarafında `ISurveyCatalog.GetAvailableSurveysAsync` ile kullanıcının erişebildiği
anketleri alın. Bu liste tamamlanmış sürümleri de kapsar. Açılış kararını host verir.
Otomatik açmadan önce `GetProgressAsync` sonucunda `ReceiptId` değerini kontrol edin.
Host kendi modalını kullanıyorsa içine aşağıdaki bileşeni yerleştirebilir.

```razor
@using SurveyBuilder.Blazor
@using SurveyBuilder.Client

<SurveyRunner SurveyId="surveyId" OnCompleted="HandleReceipt" />
```

`surveyId` bir GUID'dir. `HandleReceipt` bir `SurveyReceipt` alır. Bildirimi,
ekranı kapatmayı ve yönlendirmeyi host yönetir. [Diğer Blazor bileşenleri](../dotnet/SurveyBuilder.Blazor/README.md)
ve [MVC paneli](../dotnet/SurveyBuilder.Mvc/README.md) ayrı ayrı kullanılabilir.

## Paket uyumluluğu ve doğrulama

Mevcut beş paket adı korunur. Sunucunun çekirdek, servis ve kalıcılık kodu
`SurveyBuilder.Api` içinde dağıtılır. `SurveyBuilder.Hosting` yerel ve uzak çalıştırmayı
birleştirir. `SurveyBuilder.Excel` altıncı ve isteğe bağlı pakettir. ClosedXML yalnızca
bu pakete eklenmiştir. Aynı sürümün daha önce yayımlanmış paketleriyle bu derlemeyi
aynı kaynağa koymayın. Yeni bir yayın için benzersiz sürüm ve feed yetkisi gerekir.

Depo kökünden `dotnet run --project dotnet/Survey.Verify -- "$PWD"` ile
örnekleri, testleri, paket bağımlılıklarını ve temiz tüketici projelerini doğrulayın.
Gerçek kimlik sağlayıcısı, kurum tarama servisi ve host'un kendi layout'u ayrıca sınanmalıdır.
