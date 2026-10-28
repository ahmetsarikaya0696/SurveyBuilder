# Merkezi servisin işletimi

## Kurulum ve uyumluluk

Merkezi API .NET 8 + EF Core 8 + SQL Server kullanır. Client, MVC ve Blazor paketleri
`0.1.0-preview.4` sürümünde birlikte sınanır. Client sunucu DTO sözleşmesini kullanır;
MVC/Blazor Form.io 5.7.0 içerir. Paketler tüketiciye EF Core veya SQL bağlantısı taşımaz.
Önce merkezi API'yi güncelleyin, ardından üç paketi birlikte yükseltin. Önceki istemci
şemaları kabul edilir; yeni koşullu şemaları eski API ile kullanmayın.

1. SQL bağlantısını `ConnectionStrings__Survey`, JWT değerlerini
   `Authentication__Authority` ve `Authentication__Audience` ile secret store üzerinden verin.
2. SQL hesabının üretimde yalnızca veri okuma/yazma yetkisi olsun. Migration için ayrı,
   kısa süreli yetkili hesap kullanın. API başlangıcı migration çalıştırmaz.
3. Yedeği doğrulayın; EF idempotent migration betiğini inceleyerek uygulayın. Eski kayıtlardaki
   `LEGACY_UNASSIGNED` uygulamasını gerçek sahipliğe atamadan etkinleştirmeyin.
4. TLS reverse proxy arkasında çalıştırın. Merkezi kayıt için `survey.platform`,
   uygulama yönetimi için `survey.manage`, cevaplama için `survey.respond` kullanın.
   `application_id` ve `sub` yalnızca güvenilir kimlik sağlayıcısından gelmelidir.
5. `/health/live` süreç canlılığını, `/health/ready` SQL bağlantısı ve bekleyen migration
   bulunmadığını bildirir. Hazır olmayan servis 503 döner; bağlantı ayrıntıları yayınlanmaz.
6. X/Y smoke testini test ortamında çalıştırın. Örnek kimlik üreticisini üretime taşımayın.

## Doğrulama ve paketleme

```sh
npm ci --ignore-scripts --prefix survey-extensions
python3 scripts/verify-survey.py
```

Bu komut JS, domain, veri, HTTP, MVC, Blazor kontrollerini, gerçek HTTP X/Y örneğini,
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

Süreyi her uygulamanın sahibi belirler; sistem kendiliğinden süre uydurmaz veya veri silmez.
Silmeden önce uygulama, sürüm, tarih aralığı ve beklenen kayıt sayısını salt okunur sorguyla
belirleyin. Yetkili talebi kaydedin, gerekli export/yedeği alın, yazmaları durdurun ve yalnızca
hedef kapsamda transaction içinde silin. Kalan sayıları doğrulamadan commit etmeyin.
Versiyon şemalarını cevaplar varken silmeyin. Uygulama kapsamını SQL sorgusunda da açıkça
belirtin; subject kimliği farklı uygulamalarda aynı olabilir. Yedeklerin yaşam döngüsü,
export dosyaları ve geri yükleme sonrası silme taleplerinin yeniden uygulanması ayrıca izlenir.
Otomatik retention veya genel kullanıma açık silme endpoint'i bu sürümde bulunmaz.

## Henüz dış ortam gerektiren kontroller

SQL Server ve gerçek Chromium CI akışları doğrulandı; çalışma kimlikleri uygulama planındadır.
Hedef kimlik sağlayıcısı ile token akışı, private feed yayını ve üretim kurulumu hâlâ
gerçek hedef/kimlik bilgileri ve ayrı kanıt gerektirir. Test ortamının başarısı bunların yerine geçmez.
