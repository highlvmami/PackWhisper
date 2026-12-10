# Sürüm yayınlama

## Kısaca

```powershell
# 1. Directory.Build.props içinde PwVersion'u artır (ör. 0.3.0), PwVersionSuffix'i boşalt.
# 2. İsteğe bağlı: docs/changelog/0.3.0.tr.md ve 0.3.0.en.md ("Yenilikler" penceresinde görünür).
git tag v0.3.0
git push origin v0.3.0          # .github/workflows/release.yml çalışır
```

`v0.3.0-beta.1` gibi bir etiket **ön sürüm** (beta kanalı) olarak yayınlanır. Kararlı kanaldaki
kullanıcılar `releases/latest` adresini okur; GitHub ön sürümleri oraya koymaz, böylece betayı
yalnızca ayarlardan "Beta" kanalını seçenler görür.

## İş akışı ne yapar?

| Adım | Ayrıntı |
|---|---|
| Arayüz | `npm ci`, Vitest, `vite build` → `src/PackWhisper.Server/wwwroot` |
| Test | `dotnet test` (tümü) |
| Yayın | Uygulama self-contained (`win-x64`); Updater, CLI ve kurulum tek dosya (single-file, sıkıştırılmış) |
| İmza | `SIGNING_CERT_BASE64` sırrı varsa tüm exe'ler imzalanır (aşağıya bak) |
| Paketleme | `scripts/release/package.py` → bileşen ZIP'leri, `manifest.json`, taşınabilir ve çevrimdışı paket |
| Yayın | `gh release create` ile tüm dosyalar sürüme eklenir |

### Sürüm dosyaları

| Dosya | Kim kullanır |
|---|---|
| `manifest.json` | Uygulama (sürüm kontrolü), Updater, kurulum sihirbazı |
| `packwhisper-<bileşen>-<sürüm>.zip` | Kurulum ve güncelleme; bileşenler `deploy/components.json` içinde |
| `PackWhisper-Setup.exe` | Kurulum sihirbazı (kendi sürümünü de manifest'ten kontrol eder) |
| `PackWhisper-Portable-<sürüm>.zip` | Taşınabilir sürüm (H5): `portable.flag` + `install.json` (Kind=Portable); veriler `data\` klasöründe kalır ve kendi kendini güncelleyebilir |
| `PackWhisper-Offline-<sürüm>.zip` | Çevrimdışı tam paket: içindeki `PackWhisper-Setup.exe` aynı klasördeki manifest'i ve ZIP'leri kullanır, internet gerekmez |

### Yalnızca değişen bileşenler

`package.py` her bileşenin dosyalarından bir içerik özeti (`contentHash`) hesaplar ve önceki sürümün
`manifest.json` dosyasıyla karşılaştırır. İçerik değişmediyse bileşen **eski sürüm numarasını korur**;
güncelleyici sürümü değişmeyen bileşenleri indirmez. ZIP'ler sabit zaman damgasıyla üretildiği için
aynı içerik aynı baytları verir.

### manifest.json alanları

- `app.version`, `app.minSupportedVersion` (bunun altındaki sürümlerde güncelleme **zorunlu**), `app.changelog {tr,en}`
- `installer {version,url,sizeBytes,sha256}`
- `components[] {id,name,description,required,recommended,version,url,sizeBytes,installedSizeBytes,sha256,contentHash}`
- `npcap {minVersion,downloadPage}`

Uygulama yalnızca `https` adreslerini ve 64 haneli SHA-256 değerlerini kabul eder; her indirme
SHA-256 ile doğrulanır, uyuşmazsa dosya silinir ve kurulmaz.

`minSupportedVersion` vermek için iş akışında `package.py` çağrısına `--min-supported 0.3.0` ekle.

## Kod imzalama

İmzasız sürümler **çalışır**; Windows SmartScreen yalnızca "Tanınmayan yayımcı" uyarısı gösterir
("Ek bilgi" → "Yine de çalıştır"). İmzalamak için:

1. Bir kod imzalama sertifikası edin (OV ya da EV; EV sertifika SmartScreen itibarını hemen kazanır).
   Açık kaynak projeler için SignPath Foundation gibi ücretsiz seçenekler de var.
2. Sertifikayı parolalı `.pfx` olarak dışa aktar, base64'e çevir:
   ```powershell
   [Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx")) | Set-Clipboard
   ```
3. GitHub deposunda **Settings → Secrets and variables → Actions** altında iki sır ekle:
   `SIGNING_CERT_BASE64` ve `SIGNING_CERT_PASSWORD`.
4. Sonraki etikette "Sign" adımı `signtool` ile `PackWhisper.exe`, `PackWhisper.Updater.exe`,
   `pwhisper.exe` ve kurulum programını SHA-256 + zaman damgasıyla imzalar. İmza, paketleme
   adımından önce yapıldığı için `manifest.json` içindeki SHA-256 değerleri imzalı dosyalarındır.

EV sertifikalar donanım anahtarında (HSM/USB) tutulur ve `.pfx` olarak dışa aktarılamaz; o durumda
Azure Trusted Signing ya da sağlayıcının bulut imzalama aracı "Sign" adımının yerine konur.

## Npcap

Npcap'in lisansı, onu paketle dağıtmamıza veya sessizce kurmamıza izin vermez. Kurulum sihirbazı
yalnızca durumu kontrol eder ve resmi indirme sayfasını (<https://npcap.com/#download>) açar.
Asgari sürüm `manifest.json` içindeki `npcap.minVersion` alanında (şimdilik 1.70).

## Kurulumun Windows'a yazdıkları

| Ne | Tüm kullanıcılar | Yalnızca ben |
|---|---|---|
| Klasör | `C:\Program Files\PackWhisper` | `%LocalAppData%\Programs\PackWhisper` |
| Uygulamalar ve Özellikler | `HKLM\...\Uninstall\PackWhisper` | `HKCU\...\Uninstall\PackWhisper` |
| Dosya ilişkilendirme | `HKLM\Software\Classes` | `HKCU\Software\Classes` |
| PATH (CLI) | Sistem PATH | Kullanıcı PATH |

Dosya ilişkilendirmede başka bir programın (ör. Wireshark) sahip olduğu uzantı devralınmaz;
PackWhisper yalnızca "Birlikte aç" listesine eklenir. Yönetici izni (UAC) yalnızca "tüm kullanıcılar"
seçilince ya da seçilen klasöre yazma izni yoksa istenir.

Kaldırıcı yalnızca `install.json` içinde listelenen dosyaları siler; "Ayarlarımı ve verilerimi de
sil" işaretlenirse `%LocalAppData%\PackWhisper` klasörünü de siler. Npcap'e dokunmaz.

## Bilinen notlar

- Kurulum programı tek dosya ve self-contained olduğu için ~70 MB; .NET kurulu olmayan
  bilgisayarlarda da çalışır. İleride bir "ince önyükleyici" ile küçültülebilir.

## Runtime component

The `runtime` component holds the .NET and WPF libraries (System.*, Microsoft.*, Presentation*, native runtime files). It is split from `core` so an update downloads only the few megabytes of PackWhisper's own files while the runtime keeps its version. The release script keeps a component's version when its content hash is unchanged. Installs made before the split get the runtime component on their next update because it is required.

## Skipping versions and moved files

An installed updater plans from its own rules, so a user who jumps over a release that moved files between components (v0.10.0 to v0.12.0 moved the .NET runtime out of core) can end up without the moved files. Since v0.12.1 the installer checks, before committing an update, that a self-contained install still has hostpolicy.dll, coreclr.dll and System.Private.CoreLib.dll, and rolls the update back when they are missing. Running the current Setup.exe over such a broken install repairs it, because Setup installs every required component.
