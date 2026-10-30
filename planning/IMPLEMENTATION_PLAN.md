# Native .NET sürümü — 0.2.0-preview.1

- [x] Form.io tasarımcısını JavaScript gerektirmeyen Razor form düzenleyiciyle değiştir.
- [x] Blazor renderer'ı C# alan bileşenleriyle değiştir; koşullar ve cevap temizliği C# içinde çalışsın.
- [x] Mevcut JSON sözleşmesini, merkezi API/SQL Server yapısını ve X/Y izolasyonunu koru.
- [x] Merkezi adres ve mevcut authentication ticket için yapılandırılabilir entegrasyon ekle.
- [x] Özel token yenileme/Blazor circuit sağlayıcısı kaydını destekle.
- [x] Python runner/smoke ve npm/Form.io/demo dosyalarını kaldır; C# doğrulama runner'ı ekle.
- [x] .NET-only CI, paket içerik kontrolü ve temiz NuGet tüketicilerini güncelle.
- [ ] Gerçek merkezi API/kimlik sağlayıcısı ile üretim bağlantısını doğrula (adres/kurum ayarları gerekli).
- [ ] Gerçek private feed'e yayınla (feed ve yetki gerekli).

Kapsam değişikliği: sürükle-bırak yerine standart Razor form düzenleme; salt okunur önizleme.
Gerçek tarayıcı otomasyonu kaldırıldı; native C# etkileşimleri bUnit, HTTP akışı C# smoke ile sınanır.
Blazor'un Microsoft framework JavaScript çalışma zamanı mimari gereğidir; özel uygulama JavaScript'i yoktur.
