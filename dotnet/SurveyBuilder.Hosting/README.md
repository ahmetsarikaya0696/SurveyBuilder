# SurveyBuilder.Hosting 0.4.0-preview.4 — .NET 10

Katılımcı erişimi için yönetim ekranından yayımlanan her sürüme bir kullanıcı veya kurum atayın.
Kiracı ve kurum bilgilerini sunucu kimliğinden okuyun. `Survey:Hosting:TenantIdClaim` ve
`Survey:Hosting:OrganizationIdClaim` varsayılan olarak `tenant_id` ve `organization_id` kullanır.
Kurum üyeleri kendi yanıtlarını ayrı kaydeder. Süresi dolan veya kaldırılan atama erişim sağlamaz.

## 1. Yerel NuGet kaynağı

Repo kökünde `dotnet msbuild dotnet/Survey.Pack.proj` çalıştırın. artifacts/packages klasörünü NuGet kaynağı olarak ekleyin.
MVC projesinde aşağıdaki referansı kullanın.

```xml
<PackageReference Include="SurveyBuilder.Hosting" Version="0.4.0-preview.4" />
```

Hosting transitif olarak SurveyBuilder.Mvc ve Client 0.4.0-preview.4 ile SurveyBuilder.Api 0.4.0-preview.4 getirir.
Önceki doğrudan MVC, API ve Client referanslarını kaldırın veya burada belirtilen sürümlerle eşitleyin.
Merkezi sürüm yönetiminde Directory.Packages.props dosyasını güncelleyin.
WASM projesine Hosting eklemeyin. Blazor 0.4.0-preview.4 bileşeni kalabilir.
İstemcide doğrudan SurveyBuilder.Client kullanıyorsanız 0.4.0-preview.4 seçin.


## 2. Önceki kayıtları değiştirin

Önceki örnekten kopyalanan SurveyHosting.cs dosyasını ve using SurveyIntegration satırını kaldırın.
AddHostedSurveys, AddSurveyIntegration, AddSurveyBuilderMvc, AddSurveyApi ve MapSurveyApi kayıtlarını tekrarlamayın.
Mevcut Identity, yetkilendirme, controller ve Razor kayıtları korunur.

İlk kurulum için appsettings.Development.json örneği aşağıdadır.
ConnectionStrings:Survey değerini kendi SQL Server test veritabanınıza yönlendirin.

```json
{
  "ConnectionStrings": {
    "Survey": "Server=(localdb)\\MSSQLLocalDB;Database=SurveyLocalTest;Integrated Security=True;TrustServerCertificate=True"
  },
  "Survey": {
    "RuleRunner": "Disabled",
    "Hosting": {
      "Mode": "InProcess",
      "ExposeApi": false,
      "PermissionRoles": {
        "survey.manage": "SurveyAdministrator",
        "survey.respond": "Participant"
      }
    },
    "Routes": {
      "Builder": "anket/yonetim",
      "Platform": "anket/platform",
      "Response": "anket/cevap"
    }
  }
}
```

Participant örnek katılımcı rolüdür. Kendi mevcut rolünüzü yazın.
Production ortamında da RuleRunner=Disabled ayarlayın. Özel C# kuralları çalışmaz.
Veritabanı parolalarını ortama veya gizli bilgi deposuna koyun.

## 3. Program.cs

```csharp
using Survey.Api;
using SurveyBuilder.Hosting;

// Mevcut Identity ve yetkilendirme kayıtlarından sonra, Build öncesinde
builder.Services.AddSurveyModule(builder.Configuration);

var app = builder.Build();

// Bu bloğu MapHostedSurveysAsync ve Run öncesine koyun.
// Yalnız dağıtım yetkilisi komut satırından çalıştırmalıdır.
if (args.Contains("--setup-survey") && app.Environment.IsDevelopment())
{
    await app.Services.MigrateSurveyAsync();
    var id = await app.Services.RegisterSurveyApplicationAsync("PORTAL", "Kurum Portalı");
    Console.WriteLine($"Survey:Hosting:ApplicationId = {id}");
    return;
}

// Mevcut middleware sıralamasına uyarlayın. Aynı kaydı iki kez eklemeyin.
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
await app.MapHostedSurveysAsync();
app.MapControllers();
// Mevcut MVC ve Blazor endpoint'leri burada kalır.
app.Run();
```

MVC proje dizininde, yalnız test veritabanına karşı çalıştırın.

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"
dotnet run --no-launch-profile -- --setup-survey
```

Yazdırılan GUID'i Survey:Hosting:ApplicationId ayarına ekleyin. Örneğin aynı PowerShell oturumunda
$env:Survey__Hosting__ApplicationId değerine çıktıyı atayın ve dotnet run çalıştırın.
Uygulama kodunu ilk kurulumdan önce değiştirin. Aynı etkin kod ve ad aynı GUID'i döndürür.
Başka uygulamanın kodunu kullanmayın. Kod ve GUID sunucu yöneticisinin denetimindedir.
Kurulum işlemini herkese açık bir HTTP endpoint'ine bağlamayın.
Üretimde migration ve uygulama kaydını ayrı bir yetkili dağıtım adımında yapın.

## 4. Kimlik ve politikalar

Varsayılan kaynak IdentityOptions.ClaimsIdentity.UserIdClaimType değeridir. Gerekirse Survey:Hosting:UserIdClaim ile değiştirin.
Tek doğrulanmış identity ve tek kullanıcı claim'i gerekir. Kullanıcı ID'si en fazla 200 karakterdir.
Oturumda application_id varsa yapılandırılmış GUID ile eşleşmelidir.
Yetkiler doğrudan permission claim'inden veya PermissionRoles eşlemesinden gelir.
Yalnızca sisteme giriş yapmak yönetici ya da katılımcı izni kazandırmaz.
Yönetim, kural ve platform ekranları ayrıca varsayılan olarak SurveyAdministrator, SurveyDeveloper ve
SurveyPlatformAdministrator rollerini denetler. Kural ve platform yetkileri survey.rules ve survey.platform'dur.
Platform yetkisi uygulamalar arası erişim verir. Gerekmiyorsa tanımlamayın.
Survey:Hosting altındaki Management, Respondent, Rules, Platform ve Health alanları isteğe bağlı mevcut policy adlarıdır.
Bu politikaları uygulamanızda önceden tanımlayın. Ek politika olmadan yerel servis çağrısında default ve varsa fallback politikaları uygulanır.
Kendi ISurveyUserContext implementasyonunuzu AddSurveyModule öncesi scoped kaydedebilirsiniz.

InProcess modunda MVC ve BFF doğrudan ISurveyOperations kullanır. HTTP ya da BaseAddress gerekmez.
ExposeApi=false iken ham API ve health rotaları açılmaz. İsterseniz ExposeApi=true ve PathPrefix=anket/servis seçin.
Blazor Client tarafında eski AddSurveyBffClient kaydını ve SurveyRoutes.Response eşlemesini koruyun.
BFF için RequestVerificationToken başlık adını kullanın. WebAssembly içine anahtar taşımayın.

## 5. Ayrı API'ye geçiş

MVC yapılandırmasında Survey:BaseAddress HTTPS adresini, API ön ekini de içerecek şekilde ayarlayın.
Örneğin https://survey.example.org/anket/servis/ kullanın.
Survey:Hosting:Mode=Remote ve Survey:Hosting:RemoteAntiforgery=true seçin.
Diğer sunucuda bu paketle ExposeApi=true kullanıldığında session/antiforgery yolu hazırdır.
Merkezi sunucuda kendi authentication kaydınızın hedef kullanıcıyı doğrulaması gerekir.
Tek uygulamaya sabitlenen IdentityContext yerine çok uygulamalı API'de güvenilir kimlikten uygulama kapsamı çıkaran ISurveyUserContext kaydedin.
Standart bağımsız JWT API sunucusu bu CSRF yolunu sağlamıyorsa ve yalnız bearer kabul ediyorsa RemoteAntiforgery=false kullanın.
Tarayıcı ile MVC/BFF arasındaki CSRF doğrulaması her iki durumda da sürer.

Remote modunda oturumdaki access_token ve expires_at okunur. Token'ın hedefi merkezi API olmalıdır.
Identity cookie tek başına bu token'ı üretmez. Host kendi ISurveyAccessTokenProvider veya
ISurveyAuthenticationProvider kaydını verebilir. Oturumunuzu ve token yenilemeyi host yönetir.
RemoteAntiforgery açıkken Authorization başlığı gerekir. Her yazma öncesi aynı kimlikle merkezi sunucudan
yeni antiforgery belirteci ve çerezi alınır. Tarayıcının oturum çerezi dışarı gönderilmez.
GetChallenge için sunucu varsayılan RequestVerificationToken başlık adını kullanmalıdır.
Aynı isteği otomatik olarak tekrar göndermeyin. Yetkisiz API çağrılarını giriş ekranına yönlendirmek yerine
401/403 döndürecek şekilde mevcut cookie handler'ınızı ayarlayın.

## 6. Doğrulama

Repo kökünde `dotnet run --project dotnet/Survey.Verify` çalıştırın. HostingChecks yalnız TestServer ve SQLite kullanır. Test kimliklerini uygulamaya taşımayın.

