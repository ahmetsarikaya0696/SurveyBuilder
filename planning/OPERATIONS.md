# Merkezi servisin işletimi

## Kurulum ve uyumluluk

Merkezi API .NET 10, EF Core 10 ve SQL Server kullanır. Client, MVC ve Blazor
paketlerini aynı sürümden seçin. Bu üç paket tüketiciye EF Core veya SQL bağlantısı
taşımaz. Önce merkezi API'yi güncelleyin, ardından istemci paketlerini birlikte
yükseltin. Yeni şema özelliklerini kullanmadan önce bütün istemcileri doğrulayın.

1. SQL bağlantısını `ConnectionStrings__Survey`, JWT değerlerini
   `Authentication__Authority` ve `Authentication__Audience` ile secret store üzerinden verin.
2. SQL hesabının üretimde yalnızca veri okuma/yazma yetkisi olsun. Migration için ayrı,
   kısa süreli yetkili hesap kullanın. API başlangıcı migration çalıştırmaz.
3. Yedeği doğrulayın; EF idempotent migration betiğini inceleyerek uygulayın. Eski kayıtlardaki
   `LEGACY_UNASSIGNED` uygulamasını gerçek sahipliğe atamadan etkinleştirmeyin.
4. TLS reverse proxy arkasında çalıştırın. Merkezi kayıt için `survey.platform`,
   uygulama yönetimi için `survey.manage`, cevaplama için `survey.respond` kullanın.
   `application_id`, `sub` ve kullanılıyorsa `tenant_id` ile `organization_id`
   yalnızca güvenilir kimlik sağlayıcısından gelmelidir.
5. `/health/live` süreç canlılığını, `/health/ready` SQL bağlantısı ve bekleyen migration
   bulunmadığını bildirir. Hazır olmayan servis 503 döner; bağlantı ayrıntıları yayınlanmaz.
6. X/Y smoke testini test ortamında çalıştırın. Örnek kimlik üreticisini üretime taşımayın.

## Mevcut sürümlere erişimi koruma

Atama denetimi varsayılan olarak açıktır. Bu değişiklik, yayımlanmış ancak henüz
kimseye atanmamış sürümlere katılımcı erişimini de kapatır. Kesintiyi önlemek için
yeni API'yi genel trafiğe açmadan önce şu adımları tamamlayın.

1. Her uygulamada yanıt beklenen sürümleri ve geçmiş yanıtını okuyacak katılımcıları
   belirleyin. Eski anketlerin kiracı alanı boştur. Yeni bir `tenant_id` değeriyle bu
   kayıtlara erişilemez. Eski taslak ve yanıtlarda kurum alanı da boştur.
   Oturuma sonradan `organization_id` eklenirse eski taslaklar ve kişisel yanıtlar
   görünmez. Kiracı ve kurum eşlemelerini geçişten önce ayrıca doğrulayın.
2. SurveyBuilder veritabanı için `TenantAssignmentsAndAttachments` dahil bekleyen
   migration betiğini gözden geçirin. Host uygulamanın migration geçmişini koruyun.
3. `survey.manage` izni ve doğrulanmış `sub` ile yönetim panelinden veya
   [atama API'sinden](CENTRAL_SERVICE.md) her sürüme kullanıcı ya da kurum atayın.
   `Survey:AllowUnassigned` değerini `false` bırakın. Bu ayarı açmak, sunucudaki
   hiçbir zaman atama yapılmamış tüm kiracısız sürümlerin erişimini genişletir.
4. Atanmış kullanıcıyla listeleme, taslağa devam ve gönderimi sınayın.
   Atanmamış bir kullanıcı ve farklı kiracı ile aynı sürümün listede bulunmadığını
   ve doğrudan okumanın 404 döndürdüğünü doğrulayın. Atamayı geri alarak
   taslağa ve belgeye erişimin de kesildiğini kontrol edin.
5. Belge kullanıyorsanız [özel depolama ve tarama](ATTACHMENTS.md) ayarlarını
   tamamlayın. Veritabanı ve belge deposu için tutarlı yedekler alın.

## Validasyon işçisi

1. Merkezi SQL Server'a `VersionValidationRules` dahil bekleyen EF migration'larını uygulayın.
   Mevcut sürümlerin kural sütunları boş başlar.
2. API'nin erişebildiği, validasyona ayrılmış bir Linux Docker Engine ve CLI hazırlayın.
   Üretimde ayrı bir rootless daemon kullanın ve bellek, CPU ve PID sınırları için cgroup
   delegasyonunu etkinleştirin. İmajı aşağıdaki komutla deponun kökünden **API'nin
   kullandığı daemon'da** oluşturun. Uzak daemon kullanılıyorsa `DOCKER_HOST` ve taşıma
   kimliği API sürecinin ortamında yapılandırılır.
3. Geliştiriciye özel C# editörü MVC'de varsayılan olarak kapalıdır. Bu özelliği
   kullanacaksanız `Survey:Ui:EnableDeveloperEditor=true` ayarını yapın. Geliştiriciye
   hostta `SurveyDeveloper` rolünü, merkezi token'da ilgili `application_id` ve
   `permission=survey.rules` claim'lerini verin. Çok örnekli MVC dağıtımlarında
   Blazor Server için oturum yakınlığı kullanın.

```sh
docker build -f dotnet/Survey.RuleWorker/Dockerfile -t survey-rule-worker:1 .
```

Her derleme, örnek test veya kurallı cevap için ayrı, ağsız, salt okunur bir Linux
container'ı kullanılır. İşçi yalnızca o işin girdisini alır. API'nin SQL bağlantısı,
host token'ı ve dosya sistemi işçiye verilmez. Validator, .NET 10 temel kitaplıklarını
ve imajdaki FluentValidation 12.1.1'i kullanır. Kod içinden uygulama DI servislerine
veya dış API'lere erişim sağlanmaz. İşçi başına 1 CPU, 512 MiB bellek ve 9 saniye;
API örneği başına dört etkin iş sınırı uygulanır. İşçi yanıt veremezse sunucu 503
döner ve yeni cevap kaydı oluşturmaz. Önceden kabul edilen aynı gönderimin tekrarı
mevcut makbuzu alır. Yayımlanmış derlemelerin çalışması için aynı işçi sözleşmesi ve
uyumlu FluentValidation sürümü korunmalıdır.

## Doğrulama ve paketleme

```sh
dotnet run --project dotnet/Survey.Verify
```

Bu komut C# domain, veri, HTTP, MVC, Blazor kontrollerini, gerçek HTTP X/Y örneğini,
pack ve temiz tüketici derlemelerini çalıştırır. Paketler `artifacts/packages` altındadır.
`surveybuilder-checks.yml` aynı kontrolleri CI'da ve ek veri testlerini geçici SQL Server
üzerinde çalıştırmak için tanımlanmıştır. Workflow tanımlanmış olması başarı kanıtı değildir.
SQL testleri `SURVEY_TEST_SQLSERVER` bağlantısı verilirse migration kullanır; her fixture
rastgele `SurveyTest_` veritabanı oluşturup yalnızca onu siler. Paylaşılan üretim SQL
sunucusuna test bağlantısı vermeyin. SQL modu paralel aynı-kullanıcı gönderimini de sınar.

Private feed yayını için hedef URL ve yayın kimliği gerekir. `dotnet nuget push` komutuna
paket dosyasını, hedef feed'i ve secret store'dan yayın anahtarını verin; anahtarı kaynak
kontrolüne yazmayın. Bu depoda gerçek feed yayını yapılmış değildir.

## Gözlemleme

API hata yanıtları `traceId`, yanıt başlıkları sunucunun ürettiği `X-Correlation-ID` taşır.
Beklenmeyen hata logları yalnızca exception türü ve trace kimliğini yazar. Proxy/APM'de
Authorization, cookie ve request/response body kaydını kapatın; EF sensitive-data logging
etkinleştirmeyin. 5xx, 409, 503, gecikme ve SQL kapasitesini izleyin. Cevap metni ve kullanıcı
kimliğini metrik etiketi yapmayın. Log saklama süresini ayrıca sınırlandırın.

## Yedekleme ve geri yükleme

İşletim ekibi kabul edilen veri kaybı süresini (RPO) ve geri dönüş süresini (RTO) belirler.
Buna göre tam/fark/log yedekleri planlanır; şifreli, erişimi sınırlı ve sunucudan bağımsız
kopyalar tutulur. FULL recovery kullanılıyorsa log yedekleri düzenli alınmalıdır.

Geri yükleme tatbikatında yedeği ayrı SQL instance/veritabanına yükleyin, bütünlük kontrolü
ve migration durumunu doğrulayın, X/Y izolasyonunu ve cevap sayılarını kontrol edin.
Sonucu süre ve son geri yüklenebilir zamanla kaydedin. Üretim geçişinde yazmaları durdurun,
son log yedeğini alın, doğrulanmış noktaya dönün ve connection secret'ını kontrollü değiştirin.
Şema geri alma için veri kaybettirebilen Down migration yerine önceki API'nin uyumluluğunu
ve yedekten geri dönüşü değerlendirin; geri yükleme sonrasındaki cevaplar kaybolabilir.

## Saklama ve kontrollü silme

Yanıtların saklama süresini her uygulamanın sahibi belirler. Bağlanmamış belgeler
24 saat sonra otomatik temizliğe uygun hale gelir. Ayrıntılar için
[belge yaşam döngüsüne](ATTACHMENTS.md) bakın.
Silmeden önce uygulama, sürüm, tarih aralığı ve beklenen kayıt sayısını salt okunur sorguyla
belirleyin. Yetkili talebi kaydedin, gerekli export/yedeği alın, yazmaları durdurun ve yalnızca
hedef kapsamda transaction içinde silin. Kalan sayıları doğrulamadan commit etmeyin.
Versiyon şemalarını cevaplar varken silmeyin. SQL sorgusunda uygulama ve kiracı
kapsamını açıkça belirtin. Aynı kullanıcı kimliği başka kapsamlarda da bulunabilir.
Yedeklerin yaşam döngüsü,
export dosyaları ve geri yükleme sonrası silme taleplerinin yeniden uygulanması ayrıca izlenir.
Tamamlanmış yanıtlar için otomatik silme veya genel kullanıma açık silme endpoint'i bulunmaz.

## Henüz dış ortam gerektiren kontroller

SQL Server ve C# HTTP/bUnit akışları CI ile sınanır. Bu sürüm gerçek tarayıcı otomasyonu içermez.
Hedef kimlik sağlayıcısı ile token akışı, private feed yayını ve üretim kurulumu hâlâ
gerçek hedef/kimlik bilgileri ve ayrı kanıt gerektirir. Test ortamının başarısı bunların yerine geçmez.
