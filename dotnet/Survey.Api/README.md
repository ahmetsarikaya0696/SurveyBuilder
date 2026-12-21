# Merkezi Survey API (.NET 10)

MVC ve WASM uygulamalarından ayrı çalışır. SQL Server şemasını önceden hazırlayın.
ConnectionStrings__Survey değerini ortamdan sağlayın. Kayıtlı uygulamanın GUID değerini kullanın.
Bearer varsayılandır. Mixed modunda Authentication__Authority ve Authentication__Audience ayarlarını koruyun.
Basic modunda JWT gerekmez. Platform yönetimi ve özel kural geliştirme yalnız JWT ile yapılır.

## Yerel yönetim hesabı (PowerShell, repo kökü)

```powershell
dotnet dev-certs https --trust
$env:Authentication__Mode = 'Basic'
$env:Survey__RuleRunner = 'Disabled'
$env:Authentication__Accounts__0__Username = 'mvc'
$env:Authentication__Accounts__0__ApplicationId = Read-Host 'Uygulama GUID'
$env:Authentication__Accounts__0__Subject = 'mvc-service'
$env:Authentication__Accounts__0__Permission = 'survey.manage'
$bytes = New-Object byte[] 32
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$key = [Convert]::ToBase64String($bytes)
$sha = [Security.Cryptography.SHA256]::Create()
$env:Authentication__Accounts__0__KeyHash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key))).Replace('-', '')
$sha.Dispose()
$credential = New-Object PSCredential('mvc', (ConvertTo-SecureString $key -AsPlainText -Force))
Remove-Variable key, bytes
dotnet run --project dotnet/Survey.Api --no-launch-profile -- --urls https://localhost:7043
```

İkinci terminalde PowerShell 7 ile yanıt kodlarını kontrol edin. İlk istek 401, ikincisi 401 döndürmeli.

```powershell
$url = 'https://localhost:7043/api/management/surveys/'
(Invoke-WebRequest $url -SkipHttpErrorCheck).StatusCode
(Invoke-WebRequest $url -Headers @{ Authorization = 'Basic !!!' } -SkipHttpErrorCheck).StatusCode
```

Başarılı istek için ilk terminaldeki son komutu çalıştırmadan önce bir arka plan görevi başlatın
veya aynı oturumda sunucuyu ayrı süreç olarak çalıştırıp aşağıdaki çağrıyı yapın.

```powershell
Invoke-RestMethod https://localhost:7043/api/management/surveys/ -Authentication Basic -Credential $credential
```

Her çalıştırmada anahtar yenilenir. Üretimde 32 rastgele bayttan üretilen Base64 anahtarı
yalnız sunucudaki gizli bilgi deposunda saklayın. API tarafında anahtar metninin SHA-256 hex özetini kullanın.
Düz HTTP üzerinden anahtar göndermeyin. Kestrel'e kadar HTTPS kullanın.
Her yeni hesap için 0 yerine farklı indeks kullanın. Her uygulama ve Subject çifti benzersiz olmalıdır.
survey.respond hesabı tek bir kişiye aittir. Çok kullanıcılı Blazor için Mixed ve kullanıcı JWT'si kullanın.
MVC yönetim anahtarını WASM'a aktarmayın. MVC uçlarında yerel yönetici yetkisini de kontrol edin.
