# SurveyBuilder.Blazor

Anketi etkileşimli Blazor sayfasında veya iletişim kutusunda açın. UI paketi MudBlazor veya uygulamaya özel JavaScript gerektirmez. Dosya seçiminde standart Blazor `InputFile` bileşenini kullanır.

## Kayıt ve kullanım

WebAssembly istemcisinde `AddSurveyBffClient` ile aynı kaynaktaki host adresini kaydedin. Host, `AddSurveyIntegration` ile denetleyicileri ve sunucudaki kimlik sağlayıcısını yapılandırır. Merkezi API için erişim belirtecini veya uygulama sırrını WebAssembly'ye koymayın. Blazor Server kullanıyorsanız her devrenin kullanıcısını bilen bir sağlayıcı kaydedin. HTTP oturumuna bağlı sağlayıcı MVC ve BFF istekleri içindir.

Ortak tema seçenekleri için istemciye isteğe bağlı olarak şu kaydı ekleyebilirsiniz.

```csharp
using SurveyBuilder.Blazor;
using SurveyBuilder.Client;

builder.Services.AddSurveyBuilderBlazor(ui =>
{
    ui.ThemeMode = SurveyThemeMode.Host;
    ui.Classes.Input = "form-control";
    ui.Classes.PrimaryButton = "btn btn-primary";
});
```

Aşağıdaki örneklerde `surveyId` ve `versionId` birer `Guid`, `HandleReceipt` ise `SurveyReceipt` alan bir metottur. Uygulamanızda uygun bileşeni seçin.

```razor
@using SurveyBuilder.Blazor

<SurveyRunner SurveyId="surveyId" OnCompleted="HandleReceipt" />
<SurveyDialog SurveyId="surveyId" @bind-Visible="isOpen" OnCompleted="HandleReceipt" />
<SurveyReadOnly SurveyId="surveyId" VersionId="versionId" />
```

- `SurveyRunner` taslağı yükler. İleri düğmesi o ana kadarki adımları doğrular ve kaydeder. Geri düğmesi yalnızca gezinir. Önizle düğmesi son adımı kaydeder ve yanıtların özetini gösterir. Gönder düğmesi kaydedilen sürümü tamamlar. Başarılı gönderimden sonra `OnCompleted` bir kez çağrılır.
- `SurveyDialog` sayfanın kalanını kilitlemeden açılan bir HTML iletişim kutusudur. Kapat düğmesi ve Escape tuşu `OnCancelled` olayını tetikler. `SurveyRunner Mode="Dialog"` aynı bileşeni kullanır. Modal odak yönetimini host sağlıyorsa kendi dialog bileşeninin içine sayfa modundaki `SurveyRunner` bileşenini koyun.
- `SurveyReadOnly` yetkili kullanıcının belirtilen sürüme verdiği yanıtı `ISurveyResponseReader` üzerinden yükler. Soru ve seçenek etiketlerini o sürümün şemasından alır. Kullanıcı veya kurum kimliğini istemciden almaz.

## Mevcut formlar

```razor
<SurveyForm SurveyId="surveyId" SaveProgress="true" QuestionsPerStep="5" />
```

Düz şemalarda `SaveProgress` varsayılan olarak kapalıdır. `QuestionsPerStep` görünür üst seviye soru sayısıdır. Grup bölünmez. `ReviewBeforeSubmit` ile önizlemeyi, `ShowCompletedResponse` ile tamamlanan anketin salt okunur görünümünü açabilirsiniz.

Soru açıklaması ve seçim sınırları şemadan okunur. Üst sınıra ulaşınca form henüz seçilmemiş normal seçenekleri devre dışı bırakır. “Hiçbiri” gibi tek başına seçilebilen bir seçeneğe her zaman geçilebilir. Özel bir alan şablonunda `aria-describedby="@context.DescriptionId"` kullanarak formun ürettiği açıklamayı giriş alanına bağlayın. Çoklu seçimlerde `context.SetChoice` üst sınırı uygular ve çelişen işaretleri temizler.

Adımları tanımlanmış şemalarda sayfa sırası ve boyutu sunucu tanımından gelir. Bu şemalarda taslak kaydı ve önizleme daima açıktır. Özel istemciler taslak için `ISurveyDraftClient`, dosya soruları için `ISurveyFileClient` sağlamalıdır. Değişiklik çakışmasında kullanıcı güncel kaydı yüklemeyi seçene kadar yerel düzenlemeler korunur.

Belge için yüklemeden dönen GUID kaydedilir. Dosya adını bir kimlik olarak kullanmayın. Daha önce taslağa bağlanmış belgeyi değiştirirken yeni yanıtı kaydedin. BFF kullanan ekranlarda indirme bağlantısı tarayıcıyı aynı kaynaktaki yetkili uç noktaya yönlendirir. Diğer host'lar `ISurveyFileClient.DownloadFileAsync` ile kendi indirme akışlarını sağlar.

Bileşen stilleri için host tarafından üretilen `{AppAssembly}.styles.css` dosyasını ekleyin. İletişim kutusunu `--sb-text`, `--sb-surface`, `--sb-border` ve `--sb-dialog-z` değişkenleriyle özelleştirebilirsiniz.
