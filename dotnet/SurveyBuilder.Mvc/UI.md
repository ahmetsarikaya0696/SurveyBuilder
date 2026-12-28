# SurveyBuilder UI

## 2. MVC

Web SDK kullanan MVC csproj PropertyGroup içine ekleyin.

```xml
<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>
```

Restore ve rebuild yapın. Test SDK'sı 10.0.405. Testte Microsoft.AspNetCore.App.Internal.Assets 10.0.16 kullanıldı. Farklı bir SDK farklı bir paket sürümü isterse SDK'nın istediği sürümü yerel kaynağa ekleyin. JS dosyasını elle kopyalamayın.

Bildirimsel kuralları ana formda düzenleyin. C# editörü varsayılan olarak kapalıdır. Yalnızca yetkili geliştiricilere açmak için `Survey:Ui:EnableDeveloperEditor` değerini `true` yapın. Aşağıdaki `MapBlazorHub` kaydı yalnızca bu editörü kullanan klasik MVC host'ları için gereklidir.

**Soru açıklaması** alanına katılımcıya yardımcı olacak kısa bir yönerge yazabilirsiniz. Açıklama en fazla 2.000 karakterlik düz metindir. **Önizle** ile sorunun altında nasıl göründüğünü kontrol edin.

**Çoklu seçim** sorularında **Seçenekler → Çoklu seçim kuralları** bölümünü açın. Örneğin üç hizmet arasından ikisinin seçilmesini istiyorsanız her iki sınıra da `2` yazın. Ayrıca `yok|Hiçbiri` seçeneği ekleyip **Tek başına seçilecek değer** alanına `yok` yazabilirsiniz. Katılımcı iki hizmeti veya yalnızca “Hiçbiri”ni seçebilir. Soru zorunluysa en az bir yanıt gerekir. İsteğe bağlıysa boş bırakılabilir.

Başlıklarda, etiketlerde, soru açıklamalarında ve düzenli ifadelerde satır sonları veya denetim karakterleri varsa editör metni tek satırlık bir JSON dizesi olarak gösterir. Örneğin `yes|json:"İlk satır\nİkinci satır"` tek seçenektir. Metnin kendisi `json:` ile başlıyorsa `json:"json:örnek"` yazın. Bu önek olmadan yazılan düzenli ifadelerde ters eğik çizgiler aynen korunur. Karakter sınırları çözümlenmiş metne uygulanır.

Mevcut endpoint kayıtlarının yanına eksik olanları birer kez ekleyin. Mevcut middleware sırasını, YetkiNet ve CSRF ayarlarını koruyun.

```csharp
app.MapStaticAssets();
app.MapBlazorHub();
```

Mevcut appsettings içindeki Survey nesnesine yalnız Ui bölümünü birleştirin. Örnek sınıfları kendi Metronic/Bootstrap sınıflarınızla eşleştirin.

```json
{
  "Survey": {
    "Ui": {
      "ThemeMode": "Host",
      "Layout": "~/Views/Shared/_Layout.cshtml",
      "UseDefaultStyles": false,
      "IncludeServerScript": true,
      "Classes": {
        "Card": "card", "CardHeader": "card-header", "CardBody": "card-body",
        "Title": "card-title", "Label": "form-label", "Input": "form-control",
        "Select": "form-select", "Check": "form-check-input", "Table": "table",
        "PrimaryButton": "btn btn-primary", "SecondaryButton": "btn btn-light",
        "DangerButton": "btn btn-danger", "ValidationError": "text-danger"
      }
    }
  }
}
```

Host teması uygulamanın layout ve stillerini kullanır. Varsayılan Default bağımsız sayfa ve paket CSS'i kullanır. Custom, Layout yoksa stilsiz bağımsız sayfa verir. UseDefaultStyles açıkça verilirse önceliklidir. Özel stilleri .sb-root altında tutun. Host modunda CSS isteği yapılmaması beklenir. Kod alanı düzenlenebilir, varsayılan CSS'e bağlı renkli önizleme ve satır numarası gizlidir.

Editörde layout içinde base yoksa head başında yalnız bu sayfa için ekleyin. Var olan base etiketini tekrarlamayın. Göreli bağlantıları da kontrol edin.

```cshtml
@if (ViewData["SurveyInteractive"] is true)
{
    <base href="@Url.Content("~/")">
}
```

Layout zaten blazor.server.js başlatıyorsa IncludeServerScript false olmalı. Aynı belgede iki Blazor başlangıç betiği yüklemeyin. Alternatif bir Blazor başlatma modeli kullanıyorsanız gerçek sayfada etkileşimi ayrıca sınayın.

## 3. Blazor Client

Ayrı uygulamada MVC ayarları otomatik taşınmaz. Program.cs içinde örnek kayıt aşağıdadır. Projedeki gerçek sınıfları kullanın.

```csharp
using SurveyBuilder.Client;

builder.Services.Configure<SurveyUiOptions>(ui =>
{
    ui.ThemeMode = SurveyThemeMode.Host;
    ui.Classes.Input = "form-control";
    ui.Classes.PrimaryButton = "btn btn-primary";
    ui.Classes.SecondaryButton = "btn btn-light";
    ui.Classes.Select = "form-select";
    ui.RenderRadioAsSelect = true;
});
```

MudBlazor gibi bileşen tabanlı görünümler için dotnet/samples/UiChecks/Demo.razor örneğini izleyin. Örnekteki rastgele kimliği gerçek SurveyId ile değiştirin. Tema tek formda Theme parametresiyle de verilebilir. HeaderTemplate, SubmitTemplate, ValidationTemplate, StepperTemplate, QuestionTemplate, TextTemplate, RadioTemplate, SelectTemplate ve CheckboxTemplate isteğe bağlıdır. QuestionTemplate türe özel şablon verilmediğinde kullanılır. TextTemplate çok satırlı alanları da kapsar. q.Field ile şema bilgisine, q.Value ve q.SetValue ile metne, q.Selected ve q.SetChoice ile çoklu seçime erişin. Özel şablonda etiket, zorunluluk ve erişilebilirliği koruyun. ValidationTemplate API alan hatalarını gösterir. Düz anketlerde QuestionsPerStep sıfırsa tek sayfa, pozitifse görünür üst düzey alan sayısına göre adımlar oluşur. Gruplar bölünmez. Adımlı şemalarda QuestionsPerStep dikkate alınmaz. Sunucu adım sırasını doğrular. Son adım önizlemede kaydedilir. `SurveyRunner`, `SurveyReadOnly` ve `SurveyDialog` örnekleri [Blazor kılavuzunda](../SurveyBuilder.Blazor/README.md) yer alır.

## 4. Kontrol

Development ve publish çıktısında /_content/SurveyBuilder.Mvc/rules.css ile /_framework/blazor.server.js için HTML giriş sayfası yerine CSS ve JavaScript geldiğini doğrulayın. Varsa PathBase ekleyin. Kural editöründe arama yapın. Yönetim, platform, yetki, CSRF ve gerçek kullanıcı bazlı gönderimi uygulamanızda sınayın. RuleRunner ayarını değiştirmeyin.

dotnet/samples altındaki RouteChecks ve HostingChecks yerel paketlerle çalışır. UiChecks yalnız izole test içindir, sahte veri kullanır, dağıtmayın. UiChecks çalışırken Playwright kurulu test ortamında check.py çalıştırılabilir. Uygulamaların kendisi Python veya Docker gerektirmez.
