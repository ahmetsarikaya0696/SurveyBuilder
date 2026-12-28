# SurveyBuilder.Excel

Bu isteğe bağlı MVC paketi ClosedXML 0.105.1 ile anket **tanımlarını** içe ve dışa aktarır. Yanıtlar, kullanıcı ve kurum kimlikleri, atamalar, dosya içerikleri ve özel C# doğrulayıcıları çalışma kitabına girmez.

## Kurulum

SurveyBuilder MVC ve kimlik kayıtlarından sonra aşağıdaki kaydı ekleyin.

```csharp
using SurveyBuilder.Excel;

builder.Services.AddSurveyBuilderExcel();
```

Varsayılan yönetim yolunda `/survey-builder/excel/import` sayfasını açın ve örnek şablonu indirin. Mevcut bir sürümün tanımı `/survey-builder/excel/{id}/{versionId}` yolundan indirilebilir. Yönetim için `SurveyBuilderAdmin` ilkesi gerekir. Çok sunuculu kurulumda Data Protection anahtarlarını sunucular arasında paylaşın.

Önizleme veritabanına yazmaz. Hatalı satırları düzeltip dosyayı tekrar seçin. Başarılı önizlemeyi 15 dakika içinde onaylamak, panelin kullandığı oluşturma işlemiyle **yeni bir taslak** kaydeder. Önceki sürüm ve yanıtlar korunur. Kısmi içe aktarma ve otomatik yayımlama yoktur.

## Şablon sürümü 1

Başlıkları ve altı sayfayı koruyun. Satır sırası görüntüleme sırasını belirler. Boş hücreler ilgili ayarı tanıma eklemez.

| Sayfa | Doldurma kuralı |
| --- | --- |
| Meta | Tek satırda `TemplateVersion` değeri `1` ve 1–200 karakterlik `Title`. |
| Steps | İsteğe bağlı adımlar için `StepKey` ve `Title`. Her adım en az bir üst düzey soru veya grup içermeli. Adımsız bir form için yalnızca başlık satırını bırakın. |
| Questions | `QuestionKey`, `Type`, `Label` zorunlu. Türler `textfield`, `textarea`, `radio`, `selectboxes`, `container`, `date`, `number`, `file`. Üst düzey soruların `StepKey` değerleri Steps sırasını izler. Bölüm için `container` kullanın. Alt sorunun `Parent` alanına önce tanımlanan grubun tam yolunu yazın ve `StepKey` hücresini boş bırakın. Dosya soruları üst düzeyde olmalı. `VisibleWhen` ve `VisibleValue` önceden tanımlanmış koşulsuz bir seçim sorusunu ve seçenek değerini belirtir. |
| Options | Seçim sorusunun tam yolu, seçenek değeri ve etiketi. Örneğin `bilgi.onay`, `evet`, `Evet`. Soru başına 2–100 farklı seçenek. |
| Rules | Her `Target` için en fazla bir satır. `Required` için true/false, koşullu zorunluluk için `RequiredWhen` ve `RequiredValue`. Metin için uzunluk sınırları ve en fazla 500 karakterlik `Regex`. Tarih ve sayılar için `Min`, `Max` ve gerekirse önceki aynı türden alanın yolu `CompareField` ile `CompareOp` değeri (`eq`, `neq`, `gt`, `gte`, `lt`, `lte`). |
| Files | Alan anahtarı, virgülle ayrılmış uzantı listesi (`.jpg,.jpeg,.png,.pdf` veya alt kümesi) ve bayt cinsinden `MaxSizeBytes` (en çok 5242880). |

Tarihleri `yyyy-MM-dd`, sayıları noktalı ondalık metin olarak yazın. `QuestionKey` ve `StepKey` bir İngilizce harfle başlamalı, sonrasında harf, rakam ve alt çizgi içerebilir. Alanlara başvururken noktalı tam yol kullanın. Örneğin `bilgi.onay` için `Questions` içinde `Parent` değeri `bilgi`, `QuestionKey` değeri `onay` olmalı.

Yalnızca makrosuz ve dış bağlantısız `.xlsx` dosyaları desteklenir. Formülleri sabit değerlerle değiştirin. Dosya en çok 2 MiB, açılmış içerik 10 MiB, anket tanımı 256 KiB ve toplam bileşen sayısı 200 olabilir.

## Doğrudan kullanım

```csharp
var bytes = SurveyWorkbook.Export(version.Title, version.Schema, cancellationToken);
using var input = new MemoryStream(bytes);
var preview = SurveyWorkbook.Preview(input, cancellationToken);
if (preview.IsValid)
{
    SurveyContract.ValidateSchema(preview.Schema, cancellationToken);
}
```

`SurveyContract` için `SurveyBuilder.Client` ad alanını ekleyin. Hataları `preview.Errors` üzerinden sayfa, satır, sütun ve kod bazında okuyun.
