# SurveyBuilder belge alanları

## Depolamayı etkinleştirme

Belge desteği varsayılan olarak kapalıdır. Merkezi API veya `InProcess` sunucusu için
yalnızca servis hesabının erişebildiği, statik dosya servisinin dışında kalan bir
dizin tanımlayın. Tarayıcıya depolama yolu veya sunucu kimlik bilgisi göndermeyin.

```json
{
  "Survey": {
    "Files": {
      "Directory": "/var/lib/surveys/private",
      "RequireScan": true
    }
  }
}
```

`SurveyApiHost.Create` ve `AddSurveyModule` (`InProcess`) bu ayarları okur.
Uç noktaları doğrudan kaydeden farklı bir sunucuda `AddSurveyApi` ile birlikte
`services.AddSurveyFiles(privateDirectory)` çağırın. Özel bir nesne depolama
adaptörü kullanmak için önce `ISurveyFileStorage` kaydedin. Adaptörün tüm
örnekleri aynı özel depoya erişmeli, silme işlemi tekrarlandığında hata vermemelidir.

`Survey.Persistence.ISurveyFileScanner` için kurumun antivirüs servisine bağlanan bir
uygulama kaydedin. Paket kendi başına antivirüs taraması yapmaz. Antivirüs servisi
eksikse veya hata verirse zorunlu tarama kapsamında yükleme 503 ile sonuçlanır.
Tarama olumsuz sonuç verirse dosya yazılmaz. `RequireScan=false` tarama servisi
olmayan yalıtılmış testler içindir. Tarama tekrar zorunlu olduğunda daha önce
taranmamış dosyalar indirilemez veya yanıta bağlanamaz. İsteğe bağlı
`ISurveyFileValidator` kurumun ek içerik kontrolleri içindir.

## Anket şeması

```json
{
  "display": "form",
  "components": [
    {
      "type": "file",
      "key": "proof",
      "label": "Belge",
      "input": true,
      "validate": {
        "required": true,
        "allowedExtensions": [".jpg", ".jpeg", ".png", ".pdf"],
        "maxSizeBytes": 1048576
      }
    }
  ]
}
```

Belge alanı ana bileşen listesinde yer alır ve tek bir dosya kabul eder. Varsayılan
üst sınır 5 MiB'dir. Şemada daha küçük bir boyut veya daha dar bir uzantı listesi
tanımlanabilir. Dosya imzası ve uzantısı birlikte kontrol edilir. Bu kontrol,
dosyanın tüm biçim kurallarına uyduğunu veya zararsız olduğunu kanıtlamaz.

## Yükleme ve yetki

- `ISurveyFileClient.UploadFileAsync` anket, sürüm, soru anahtarı, özgün dosya adı
  ve içerik akışını alır. Dönen GUID, yanıtın ilgili alanına standart `D` biçiminde
  yazılır. Dosya adı yalnızca meta veridir. Depolama anahtarını sunucu üretir.
- İstemci, `application/octet-stream` gövdesi ve URL kodlanmış
  `X-Survey-File-Name` başlığı kullanır. Ağ geçidinde bu başlığın değerini ve
  gövdeyi günlüklere kaydetmeyin. 5 MiB'lik gövde sınırı yalnızca dosya yükleme
  ucuna özgüdür. JSON isteklerinde mevcut sınır korunur.
- `DownloadFileAsync` erişim denetiminden ve SHA-256 bütünlük kontrolünden sonra
  içeriği döndürür. `SurveyBffClient.GetFilePath` oturumla korunan indirme URL'sini
  üretir. Katılımcı yalnızca kendi oturumu, uygulaması, kiracısı, kurumu ve
  ataması kapsamında erişebilir. Atama geri alınırsa indirme de engellenir.
- BFF yazma işlemleri antiforgery doğrulamasından geçer. Merkezi API'de erişim
  için `SurveyRespondent` politikası uygulanır. Anahtar tahmini veya farklı soru
  için alınmış bir GUID, dosyayı başka bir yanıta bağlama yetkisi sağlamaz.

## Yaşam döngüsü

1. Önce soru ve izinler denetlenir. Boyut, dosya adı, imza ve tarama kontrolleri
   tamamlanınca `SurveyFiles` tablosunda `Staging` kaydı oluşturulur.
2. Yerel adaptör geçici dosyayı aynı dizinde taşır. Yazma tamamlanınca durum
   `Available` olur. Hata halinde telafi işlemi uygulanır.
3. Adım kaydı veya son gönderim ile aynı veritabanı işlemi içinde dosya `Bound`
   durumuna geçer. Bağlı dosya doğrudan silinemez. Taslaktaki belge değiştirilip
   kaydedilince eski dosya yeniden `Available` olur.
4. `DeleteFileAsync` geçici yüklemeyi siler. Her katılımcı için soru başına
   en fazla beş bağlanmamış dosya tutulur. Bağlanmamış kayıtlar 24 saat sonra
   temizliğe uygun hale gelir. Arka plan servisi 30 dakikada bir en fazla 100
   kaydı işler. Önce `Deleting` işaretiyle erişimi kapatır. Fiziksel silme
   başarısızsa sonraki çalışmalarda yeniden dener. Bağlı belgeler korunur.

Veritabanını ve özel belge deposunu birlikte yedekleyin. Yatay ölçeklemede tüm
örneklerin aynı dosya kümesini görebildiğini doğrulayın.
