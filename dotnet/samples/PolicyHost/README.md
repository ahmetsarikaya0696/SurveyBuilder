# MVC host entegrasyonu (.NET 10, SurveyBuilder.Api)

Yalnız SurveyHosting.cs dosyasını MVC projesine kopyalayın. Program.cs test çalıştırıcısıdır.
appsettings.example.json bölümünü kendi ayarlarınızla birleştirin. 
Survey:Hosting:Mode=InProcess yeterlidir. Ek politika adı gerekmiyor.
Belirtilmeyen alanlar için hostun DefaultPolicy ve varsa FallbackPolicy denetimleri birlikte uygulanır.
Oturum, SurveyBuilder yetkileri, uygulama ve kullanıcı kontrolleri korunur. Health oturum gerektirir.
Mevcut MVC authentication kaydınızı koruyun. Bu kod oturum açma hizmeti sağlamaz.

Örneğin yalnız yönetim için Survey:Hosting:Management değerini mevcut politikanızın adıyla ayarlayabilirsiniz.
Bu grupta belirtilen politika varsayılanların yerine geçer. SurveyBuilder izinleri ayrıca kontrol edilir.
Tüm isteğe bağlı anahtarlar appsettings.policies.example.json içinde gösterilmiştir.
Kullanılmayan anahtarları kaldırın. Boş veya bilinmeyen politika adları başlangıçta reddedilir.
Aynı kurum politikası birden çok alanı koruyabilir.
Paketin SurveyManager, SurveyRespondent, SurveyPlatformAdmin ve SurveyRuleDeveloper adları ayrılmıştır.
Hostta bu adlarla politika tanımlamayın. Varsayılan authentication scheme ve MVC girişleri korunur.

    using SurveyIntegration;
    builder.Services.AddHostedSurveys(builder.Configuration);

Mevcut Program.cs içinde Build öncesinde kaydedin. Daha önce eklediyseniz AddSurveyApi çağrısını kaldırın.
UseRouting, UseAuthentication ve UseAuthorization sonrasında, Run öncesinde:

    await app.MapHostedSurveysAsync();

Ayrıca MapSurveyApi veya global UseMiddleware<SurveyHttpBoundary> çağırmayın.
Tüm API yolları /survey-service ön eki alır. Sağlık kontrolü /survey-service/health/live.
Survey:Hosting:Mode=Remote yerel rotaları ve veritabanı kaydını kapatır. Dış istemci kaydı ayrıdır.
Ayar değişikliğinde uygulamayı yeniden başlatın. Yerel host doğrudan bellek içi MVC çağrısı sağlamaz.

Varsayılan bağlam `application_id` (GUID), `sub` ve `permission` claim'lerini bekler.
`tenant_id` kiracıyı, `organization_id` katılımcının kurumunu belirtir. Bunlar isteğe bağlıdır.
Gerekirse ISurveyUserContext için kendi scoped adaptörünüzü kaydedin.
İzinler survey.manage, survey.respond, survey.rules ve survey.platform şeklindedir.
Kimliği güvenilir sunucu oturumundan alın. Yazma isteklerinde mevcut antiforgery çerezi ve
IAntiforgery.GetAndStoreTokens ile üretilen request token, yapılandırılmış header üzerinden gereklidir.
Yetki kontrolü yalnız bu API rotalarına uygulanır. MVC yönetim ve BFF uçları ayrı yapılandırılır.

## Katılımcılara erişim verme

Örnek ayarlarda `Survey:AllowUnassigned` varsayılan değeri olan `false` olarak kalır.
Katılımcının hem `survey.respond` izni hem de sürüme geçerli bir ataması olmalıdır.
Yönetici, `survey.manage` izni ve kendi `sub` değeriyle
`POST /survey-service/api/management/surveys/{id}/versions/{versionId}/assignments/`
adresine `{"userId":"demo-user"}` göndererek ilgili kullanıcıya erişim verir.
Kurum atamasında gövde yalnızca `{"organizationId":"demo-org"}` olabilir.
Her iki işlem de hostun antiforgery denetiminden geçer. Yol ön ekini değiştirdiyseniz
`/survey-service` bölümünü yeni değerle değiştirin.

Yayımladıktan sonra katılımcı oturumuyla `GET /survey-service/api/surveys/` listesini
kontrol edin. Yeni sürüm için ayrı atama yapın. Ayrıntılar
[merkezi servis rehberinde](../../../planning/CENTRAL_SERVICE.md) yer alır.

## Örneği sınama

Test için bu dizinde yerel feed etkin durumdayken dotnet run çalıştırın.
Test cookie şeması yalnız yerel test sürecinde çalışır. Gerçek kurum politikaları veya SQL bağlantısı test edilmez.
