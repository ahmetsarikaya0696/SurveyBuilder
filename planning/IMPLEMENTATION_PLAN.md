# Merkezi Anket Sistemi — uygulama planı

Hedef: Tek merkezi Survey API + SQL Server. X ve Y uygulamaları NuGet istemcileri ve
MVC/Blazor UI paketleriyle bağlanır. Tüketici uygulamalar veritabanına erişmez.
Paket kurulumu merkezi servis kurulumunun yerine geçmez.

Durum: `[x]` doğrulandı, `[ ]` açık. Bir üst task ancak bütün alt taskları bitince tamamlanır.
Her geliştirme testleri ve gerekli README değişiklikleriyle atomik commit olarak kaydedilir.

## T01 — Merkezi mimari ve uygulama kapsamı
- [x] Mevcut domain, doğrulama, EF Core ve migration temelini koru.
- [x] Merkezi servis / istemci / UI sorumluluklarını tanımla.
- [x] Uygulama kimliğini zorunlu hale getir.
  - [x] ApplicationId, benzersiz ApplicationCode ve görünen ad kaydı.
  - [x] Anket → uygulama foreign key; eski verinin kontrollü sahiplik ataması.
  - [x] Uygulama bağlamını yalnızca doğrulanmış kimlikten üret; request gövdesine güvenme.
  - [x] Listeleme, okuma, düzenleme, yayınlama, kapatma ve cevaplamada kapsam uygula.
  - [x] X → Y erişimini ve aynı subject değerinin bağımsız uygulamalarda kullanımını test et.
- [x] SQL Server migration ve model snapshot uyumunu doğrula.

## T02 — Merkezi HTTP API ve yetkilendirme
- [x] Çalıştırılabilir ASP.NET Core API host'u.
  - [x] SQL bağlantısını ve JWT authority/audience değerlerini dış konfigürasyondan al.
  - [x] Yönetim / cevaplama izinlerini ayır; uygulama kaydını merkezi yöneticiye sınırla.
  - [x] Uygulama kimliği ve cevap sahibini doğrulanmış claim'lerden türet.
- [x] Yönetim endpoint'leri.
  - [x] Anket oluşturma, sayfalı listeleme ve sürüm geçmişi.
  - [x] Taslak düzenleme, yeni versiyon, yayınlama ve kapatma.
  - [x] Concurrency token ile kayıp güncellemeyi engelle.
- [x] Cevaplama endpoint'leri.
  - [x] Yalnızca yayınlanmış sürümü göster; taslak/geçmişi cevaplayana açma.
  - [x] Sunucu şemasıyla doğrula ve cevap kaydet; aynı gönderime aynı makbuz.
- [x] Hata ve HTTP sözleşmesi.
  - [x] 400/401/403/404/409/413 ayrımı; iç hata/bağlantı ayrıntısı sızdırma.
  - [x] JSON boyut/derinlik sınırı ve iptal desteği.
  - [x] Gerçek HTTP pipeline üzerinden yetki, izolasyon ve concurrency testleri.

## T03 — Builder → sunucu sözleşmesi
- [x] Form.io 5.7 çıktısını desteklenen sözleşmeye dönüştür.
  - [x] Etkisiz varsayılanları açıkça tanı; bilinmeyen etkin kuralı sessizce silme.
  - [x] Soru anahtarları, zorunluluk, metin sınırları ve seçenekleri koru.
  - [x] Desteklenmeyen ayarı yoluyla birlikte kullanıcıya bildir.
- [x] Gerçek Builder çıktısı → dönüştürme → C# doğrulama sözleşme testleri.
- [x] Yönetici taslak kaydetme ve yayınlama akışını API'ye bağla.

## T04 — NuGet .NET istemcisi
- [x] `SurveyBuilder.Client`: HttpClient tabanlı, EF Core bağımlılığı olmayan istemci.
  - [x] DTO ve hata sözleşmelerini paylaş; backend entity'lerini dışarı taşıma.
  - [x] `AddSurveyClient`, BaseAddress ve token sağlayıcısı entegrasyonu.
  - [x] Listeleme, CRUD yaşam döngüsü, yayınlanmış sürüm ve cevap API'leri.
  - [x] CancellationToken, timeout, hata bilgisi; POST'a kör otomatik retry yapma.
- [x] Pack metadata, preview sürümü, XML documentation ve lisans bildirimleri.
- [x] Üretilen nupkg'yi yerel feed'den temiz tüketici projeye kur ve derle.

## T05 — MVC yönetim UI paketi
- [x] Razor Class Library: Builder, liste, sürüm durumu ve önizleme.
- [x] Form.io ve modül JS/CSS dosyalarını static web assets ile paketle.
- [x] Host cookie yetkisi + antiforgery ile BFF istekleri; merkezi token tarayıcıya çıkmasın.
- [x] Çakışma ve doğrulama hatalarını taslağı kaybetmeden göster.
- [x] Tüketici projede npm/CDN/dosya kopyalama gerektirmeyen kurulum testi.

## T06 — Blazor cevaplama UI paketi
- [x] `SurveyForm` bileşeni: anket yükleme, cevap doğrulama ve gönderim.
- [x] Loading/error/success ve çift tıklama kontrolü; OnCompleted callback.
- [x] JS Interop mount/dispose, parametre değişimi ve bağlantı kopması.
- [x] Server ve WebAssembly için host üzerinden token güvenliği; gizli anahtar bundle'a girmez.
  - [x] Respondent transport arayüzü; cookie/antiforgery BFF ve HTTP güvenlik testi.
  - [x] Yeni WASM paket tüketicisinin CI derlemesi, publish ve gerçek Chromium doğrulaması.
- [x] Nupkg üzerinden gerçek Blazor tüketici derlemesi ve bileşen testleri.

## T07 — X / Y örnek uygulamaları ve uçtan uca doğrulama
- [x] Tek merkezi servise bağlanan X ve Y örnekleri.
- [x] MVC'de oluştur → yayınla → Blazor'da cevapla → merkezde sonucu gör.
- [x] X/Y liste ve erişim izolasyonu; aynı kullanıcı kimliği ile bağımsız cevaplar.
- [x] Gerçek tarayıcı testi: yeniden yükleme, hata düzeltme, eski sürüm ve tekrar gönderim.
- [x] Gerçek SQL Server: migration, rollback davranışı ve paralel gönderim testi.
  - Kanıt: GitHub Actions 40532582267 / sql-server başarılı.

## T08 — Anket yetenekleri ve kullanıcı deneyimi
- [x] Şık başına açıklama ve yalnızca belirli seçeneklerde zorunlu açıklama.
  - [x] Editör, veri sözleşmesi, renderer ve sunucu doğrulamasını birlikte güncelle.
- [x] Koşullu sorular: sınırlı deklaratif kurallar; keyfi JavaScript çalıştırma.
  - [x] Döngü / bilinmeyen soru kontrolü; görünmeyen alanın cevap politikasını tanımla.
- [x] Hazır şablonlar; mevcut şablondan yeni taslak oluşturma.
- [x] Desteklenen editör/cevaplama akışlarında Türkçe metinler, klavye erişimi, label/hata ilişkileri ve mobil görünüm.
  - [x] Dar Türkçe soru ayarları; sürükleme gerektirmeyen soru ekleme/düzenleme.
  - [x] Metin/radio/checkbox hata ilişkileri ve eski ARIA bağlantısının temizlenmesi.
  - [x] Gerçek Chromium klavye ve 390 px mobil akışı: GitHub Actions 40583616373.
  - Kapsam desteklenen soru türleridir; tüm upstream Form.io özellikleri veya her host teması için WCAG sertifikasyonu iddiası yoktur.

## T09 — Merkezi raporlama
- [x] Uygulama ve sürüm bazında cevap sayısı / seçenek dağılımları.
- [x] Yetkili kullanıcıya sayfalı cevap listesi ve CSV çıktısı.
  - [x] CSV formül enjeksiyonunu engelle; serbest metinleri HTML olarak render etme.
- [x] Merkezi yöneticinin uygulama seçerek görüntülemesi; uygulama yetkisinin sınırı aşmaması.
  - [x] Yetkili uygulama listeleme/seçme ve rapor API’leri; kapsam testleri.
  - [x] Merkezi yönetici için uygulama seçici UI; ayrı rol ve API izni kontrolü.
- [x] Payda bilinmiyorsa cevaplanma oranı uydurma; yalnızca ölçülebilen metrikleri göster.

## T10 — Dağıtım, işletim ve sürümleme
- [x] Yapılandırma/kurulum kılavuzu, paket uyumluluk matrisi ve örnekler.
- [x] CI: .NET, JS, migration drift, pack ve temiz tüketici testleri.
  - [x] Tek doğrulama betiği, test/pack workflow ve izole SQL Server job tanımı.
  - [x] Kanıt: GitHub Actions 40583616373; SQL Server ve test/pack/Chromium job’ları başarılı.
- [x] Health/readiness, yapılandırılmış log ve correlation ID; cevap içeriğini loglama.
  - [x] Live/ready endpoint’leri, migration kontrolü ve correlation yanıt başlığı.
  - [x] Gerçek SQL üzerinde hazır/hazır değil geçişinin testi; veritabanı kaldırılınca 503, live 200.
  - Kanıt: GitHub Actions 40583616373 / sql-server başarılı.
- [x] Yedekleme/geri yükleme ve veri saklama/silme prosedürü.
- [ ] Private feed'e preview paketlerini yayınlama ve merkezi servisi hedef ortama kurma.
  - [ ] Gerekli gerçek ortam girdileri: SQL Server hedefi, kimlik sağlayıcısı, private feed ve yayınlama yetkisi.
  - [ ] Bu girdiler yokken test/pack tamamlanabilir; gerçek yayın/kurulum tamamlandı sayılmaz.

## Tamamlanma ölçütü

Tüm tasklar yalnızca kod, test ve kullanım belgesi birlikte mevcutsa tamamlanır.
Harici ortam gerektiren işler kanıt olmadan kapatılmaz. Kod çalışma alanı, test sonuçları ve
commitler kalıcı ilerleme noktasıdır; kota nedeniyle kesilen oturum kendi kendine yeniden başlamaz.

## Son doğrulama kaydı

- MVC: 9 HTTP/antiforgery/statik dosya/rapor kaçış/platform konsolu testi.
- Blazor: 3 bUnit davranış/yaşam döngüsü kontrolü.
- JavaScript: 18 test (koşullu tekli/çoklu seçim ve şablon bağımsızlığı dahil).
- Domain: 12; SQLite persistence: 12; API/istemci: 12 kontrol geçti.
- SQL Server 2022 CI: migration, rollback, izolasyon ve paralel gönderim dahil 13 kontrol geçti.
- Üç `0.1.0-preview.3` nupkg üretildi; Client/MVC/Blazor/WASM paketleri temiz tüketici projelerde derlendi.
- SQL üzerinde ayrıca 12 HTTP/yetki/readiness kontrolü geçti.
- X/Y örneğinde gerçek JWT + HTTP + SQLite zinciri çalıştı; bu bir gerçek tarayıcı testi değildir.
- Yerel Chromium socket kısıtı CI’daki gerçek Chromium çalışmasıyla aşıldı.
- Gerçek kimlik sağlayıcısı ve private feed yayını henüz tamamlanmadı.
- Gerçek Chromium E2E: MVC → Blazor Server → paketlenmiş WebAssembly → BFF → rapor akışı geçti.
- Kanıt: https://github.com/ahmetsarikaya0696/SurveyBuilder/actions/runs/40583616373

## .NET-only NuGet üretimi — preview.4

- [x] UI paketlerinin node_modules ön koşulunu kaldır; dağıtım varlıklarını lisans ve SHA-256 kaydıyla depoda tut.
- [x] Üç paketi yalnızca `dotnet msbuild dotnet/Survey.Pack.proj` ile üret.
- [x] Node.js/Python içermeyen SDK container için paketleme ve temiz tüketici publish CI kontrolü ekle.
- [x] Kurulum dokümanlarını ve örnek paket sürümlerini güncelle.

JS/Python araçları yalnızca isteğe bağlı geliştirici regresyon testlerinde kullanılır.
Merkezi API, kimlik sağlayıcısı ve SQL Server yapılandırması hâlâ gereklidir.
