# MVC host entegrasyonu (.NET 10, SurveyBuilder.Api 0.3.0-local.2)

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

Varsayılan bağlam application_id (GUID), sub ve permission claim'lerini bekler.
Gerekirse ISurveyUserContext için kendi scoped adaptörünüzü kaydedin.
İzinler survey.manage, survey.respond, survey.rules ve survey.platform şeklindedir.
Kimliği güvenilir sunucu oturumundan alın. Yazma isteklerinde mevcut antiforgery çerezi ve
IAntiforgery.GetAndStoreTokens ile üretilen request token, yapılandırılmış header üzerinden gereklidir.
Yetki kontrolü yalnız bu API rotalarına uygulanır. MVC yönetim ve BFF uçları ayrı yapılandırılır.

Test için bu dizinde yerel feed etkin durumdayken dotnet run çalıştırın.
Test cookie şeması yalnız yerel test sürecinde çalışır. Gerçek kurum politikaları veya SQL bağlantısı test edilmez.
