# SurveyBuilder.Blazor

C# Razor survey rendering without custom JavaScript, JSInterop, Form.io, npm or Python.
Only the standard Blazor framework runtime is needed in the browser.

```razor
@using SurveyBuilder.Blazor
<SurveyForm SurveyId="@surveyId" OnCompleted="@HandleReceipt" />
```

Server: register the central SurveyClient and a user-scoped, circuit-aware `ISurveyAccessTokenProvider`; use an interactive render mode.
WebAssembly: register `AddSurveyBffClient` with the same-origin BFF base address. Its host registers `AddSurveyIntegration`, authenticates the user and maps controllers.
Never put a central access token/client secret in WebAssembly. HTTP authentication-ticket token providers are for MVC/BFF requests, not long-lived Server circuits.

Text/radio/checkbox/container controls, choice-equality conditions and validation run in C#.
Hidden values are cleared and the API independently validates all submissions.
Link the host's generated `{AppAssembly}.styles.css` file so visually hidden labels
remain available to screen readers. Both sample hosts include this link.

## Merkezi taslak • 0.4.0-preview.2

~~~razor
<SurveyForm SurveyId="surveyId" SaveProgress="true" QuestionsPerStep="5" />
~~~

SaveProgress varsayılan olarak kapalıdır. Açıldığında ISurveyRespondentClient uygulaması ayrıca ISurveyDraftClient sağlamalıdır. İleri mevcut sayfayı doğrulayıp kaydeder. Geri yalnız gezinir. Son sayfa Taslağı kaydet ve Gönder seçeneklerini sunar. Yarım bırakılan geçersiz adımlar kaydedilmez. Özel StepperTemplate kullanıyorsanız Next artık Func<Task> döndürür. Olayda Task döndürün veya await kullanın.

Merkezde ResponseDrafts migration'ını önce uygulayın. Kurallar ve tam anket doğrulaması gönderimde çalışır. 409 sonrasında yerel düzenlemeleri kaybetmeden önce kullanıcı güncel kaydı yüklemeyi seçer.
