# Merkezi Anket Sistemi — uygulama planı

Hedef: Tek merkezi Survey API + SQL Server. X ve Y uygulamaları NuGet istemcileri ve
MVC/Blazor UI paketleriyle bağlanır. Tüketici uygulamalar veritabanına erişmez.
Paket kurulumu merkezi servis kurulumunun yerine geçmez.

Durum: `[x]` doğrulandı, `[ ]` açık. Bir üst task ancak bütün alt taskları bitince tamamlanır.
Her geliştirme testleri ve gerekli README değişiklikleriyle atomik commit olarak kaydedilir.

## T01 — Merkezi mimari ve uygulama kapsamı
- [x] Mevcut domain, doğrulama, EF Core ve migration temelini koru.
- [x] Merkezi servis / istemci / UI sorumluluklarını tanımla.
- [ ] Uygulama kimliğini zorunlu hale getir.
  - [ ] ApplicationId, benzersiz ApplicationCode ve görünen ad kaydı.
  - [ ] Anket → uygulama foreign key; eski verinin kontrollü sahiplik ataması.
  - [ ] Uygulama bağlamını yalnızca doğrulanmış kimlikten üret; request gövdesine güvenme.
  - [ ] Listeleme, okuma, düzenleme, yayınlama, kapatma ve cevaplamada kapsam uygula.
  - [ ] X → Y erişimini ve aynı subject değerinin bağımsız uygulamalarda kullanımını test et.
- [ ] SQL Server migration ve model snapshot uyumunu doğrula.

## T02 — Merkezi HTTP API ve yetkilendirme
- [ ] Çalıştırılabilir ASP.NET Core API host'u.
  - [ ] SQL bağlantısını ve JWT authority/audience değerlerini dış konfigürasyondan al.
  - [ ] Yönetim / cevaplama izinlerini ayır; uygulama kaydını merkezi yöneticiye sınırla.
  - [ ] Uygulama kimliği ve cevap sahibini doğrulanmış claim'lerden türet.
- [ ] Yönetim endpoint'leri.
  - [ ] Anket oluşturma, sayfalı listeleme ve sürüm geçmişi.
  - [ ] Taslak düzenleme, yeni versiyon, yayınlama ve kapatma.
  - [ ] Concurrency token ile kayıp güncellemeyi engelle.
- [ ] Cevaplama endpoint'leri.
  - [ ] Yalnızca yayınlanmış sürümü göster; taslak/geçmişi cevaplayana açma.
  - [ ] Sunucu şemasıyla doğrula ve cevap kaydet; aynı gönderime aynı makbuz.
- [ ] Hata ve HTTP sözleşmesi.
  - [ ] 400/401/403/404/409/413 ayrımı; iç hata/bağlantı ayrıntısı sızdırma.
  - [ ] JSON boyut/derinlik sınırı ve iptal desteği.
  - [ ] Gerçek HTTP pipeline üzerinden yetki, izolasyon ve concurrency testleri.

## T03 — Builder → sunucu sözleşmesi
- [ ] Form.io 5.7 çıktısını desteklenen sözleşmeye dönüştür.
  - [ ] Etkisiz varsayılanları açıkça tanı; bilinmeyen etkin kuralı sessizce silme.
  - [ ] Soru anahtarları, zorunluluk, metin sınırları ve seçenekleri koru.
  - [ ] Desteklenmeyen ayarı yoluyla birlikte kullanıcıya bildir.
- [ ] Gerçek Builder çıktısı → dönüştürme → C# doğrulama sözleşme testleri.
- [ ] Yönetici taslak kaydetme ve yayınlama akışını API'ye bağla.

## T04 — NuGet .NET istemcisi
- [ ] `SurveyBuilder.Client`: HttpClient tabanlı, EF Core bağımlılığı olmayan istemci.
  - [ ] DTO ve hata sözleşmelerini paylaş; backend entity'lerini dışarı taşıma.
  - [ ] `AddSurveyClient`, BaseAddress ve token sağlayıcısı entegrasyonu.
  - [ ] Listeleme, CRUD yaşam döngüsü, yayınlanmış sürüm ve cevap API'leri.
  - [ ] CancellationToken, timeout, hata bilgisi; POST'a kör otomatik retry yapma.
- [ ] Pack metadata, preview sürümü, XML documentation ve lisans bildirimleri.
- [ ] Üretilen nupkg'yi yerel feed'den temiz tüketici projeye kur ve derle.

## T05 — MVC yönetim UI paketi
- [ ] Razor Class Library: Builder, liste, sürüm durumu ve önizleme.
- [ ] Form.io ve modül JS/CSS dosyalarını static web assets ile paketle.
- [ ] Host cookie yetkisi + antiforgery ile BFF istekleri; merkezi token tarayıcıya çıkmasın.
- [ ] Çakışma ve doğrulama hatalarını taslağı kaybetmeden göster.
- [ ] Tüketici projede npm/CDN/dosya kopyalama gerektirmeyen kurulum testi.

## T06 — Blazor cevaplama UI paketi
- [ ] `SurveyForm` bileşeni: anket yükleme, cevap doğrulama ve gönderim.
- [ ] Loading/error/success ve çift tıklama kontrolü; OnCompleted callback.
- [ ] JS Interop mount/dispose, parametre değişimi ve bağlantı kopması.
- [ ] Server ve WebAssembly için host üzerinden token güvenliği; gizli anahtar bundle'a girmez.
- [ ] Nupkg üzerinden gerçek Blazor tüketici derlemesi ve bileşen testleri.

## T07 — X / Y örnek uygulamaları ve uçtan uca doğrulama
- [ ] Tek merkezi servise bağlanan X ve Y örnekleri.
- [ ] MVC'de oluştur → yayınla → Blazor'da cevapla → merkezde sonucu gör.
- [ ] X/Y liste ve erişim izolasyonu; aynı kullanıcı kimliği ile bağımsız cevaplar.
- [ ] Gerçek tarayıcı testi: yeniden yükleme, hata düzeltme, eski sürüm ve tekrar gönderim.
- [ ] Gerçek SQL Server: migration, rollback davranışı ve paralel gönderim testi.

## T08 — Anket yetenekleri ve kullanıcı deneyimi
- [ ] Şık başına açıklama ve yalnızca belirli seçeneklerde zorunlu açıklama.
  - [ ] Editör, veri sözleşmesi, renderer ve sunucu doğrulamasını birlikte güncelle.
- [ ] Koşullu sorular: sınırlı deklaratif kurallar; keyfi JavaScript çalıştırma.
  - [ ] Döngü / bilinmeyen soru kontrolü; görünmeyen alanın cevap politikasını tanımla.
- [ ] Hazır şablonlar; mevcut şablondan yeni taslak oluşturma.
- [ ] Tam Türkçe metinler, klavye erişimi, label/hata ilişkileri ve mobil görünüm.

## T09 — Merkezi raporlama
- [ ] Uygulama ve sürüm bazında cevap sayısı / seçenek dağılımları.
- [ ] Yetkili kullanıcıya sayfalı cevap listesi ve CSV çıktısı.
  - [ ] CSV formül enjeksiyonunu engelle; serbest metinleri HTML olarak render etme.
- [ ] Merkezi yöneticinin uygulama seçerek görüntülemesi; uygulama yetkisinin sınırı aşmaması.
- [ ] Payda bilinmiyorsa cevaplanma oranı uydurma; yalnızca ölçülebilen metrikleri göster.

## T10 — Dağıtım, işletim ve sürümleme
- [ ] Yapılandırma/kurulum kılavuzu, paket uyumluluk matrisi ve örnekler.
- [ ] CI: .NET, JS, migration drift, pack ve temiz tüketici testleri.
- [ ] Health/readiness, yapılandırılmış log ve correlation ID; cevap içeriğini loglama.
- [ ] Yedekleme/geri yükleme ve veri saklama/silme prosedürü.
- [ ] Private feed'e preview paketlerini yayınlama ve merkezi servisi hedef ortama kurma.
  - [ ] Gerekli gerçek ortam girdileri: SQL Server hedefi, kimlik sağlayıcısı, private feed ve yayınlama yetkisi.
  - [ ] Bu girdiler yokken test/pack tamamlanabilir; gerçek yayın/kurulum tamamlandı sayılmaz.

## Tamamlanma ölçütü

Tüm tasklar yalnızca kod, test ve kullanım belgesi birlikte mevcutsa tamamlanır.
Harici ortam gerektiren işler kanıt olmadan kapatılmaz. Kod çalışma alanı, test sonuçları ve
commitler kalıcı ilerleme noktasıdır; kota nedeniyle kesilen oturum kendi kendine yeniden başlamaz.
