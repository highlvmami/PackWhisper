<p align="center"><img src="assets/branding/logo-256.png" width="96" alt="PackWhisper logo" /></p>

<h1 align="center">PackWhisper</h1>
<p align="center"><b>Eğitsel ağ trafiği görselleştirici ve ağ laboratuvarı</b><br/>
<i>An educational, student-friendly Wireshark + network lab for Windows</i></p>

---

PackWhisper bilgisayarın gerçek ağ trafiğini yakalar ve Kurose & Ross'taki çizimler gibi
anlaşılır hale getirmeyi hedefler: protokolleri katman katman açıklar, TCP tıkanıklık
kontrolü/yönlendirme/NAT gibi konuları simülasyonlarla öğretir, yerleşik ağ araçları,
görevler, mini CTF ve hoca modu içerir.

> **Durum:** Aşama 2 / 14 — güncelleme sistemi ve kurulum sihirbazı. Tam yol haritası aşağıda.

## İçindekiler
- [Aşama 2'de neler var](#aşama-2de-neler-var)
- [Aşama 1'de neler var](#aşama-1de-neler-var)
- [Hızlı başlangıç](#hızlı-başlangıç)
- [Mimari](#mimari)
- [Testler](#testler)
- [Güvenlik ve gizlilik](#güvenlik-ve-gizlilik)
- [Bilinen sınırlamalar](#bilinen-sınırlamalar)
- [Yol haritası](#yol-haritası)
- [Lisanslar](#lisanslar)

## Aşama 2'de neler var

| ID | Özellik | Durum |
|---|---|---|
| O3 | Açılışta sürüm kontrolü ("Sürüm kontrol ediliyor…", en fazla 3 sn bekler; internet yoksa sessizce geçer) | ✅ |
| O3 | Ayarlar → Güncellemeler: mevcut sürüm, son kontrol zamanı, otomatik kontrol, Kararlı/Beta kanalı, "Sürümü kontrol et" | ✅ |
| O3 | Güncelleme penceresi: Şimdi güncelle / Daha sonra / Bu sürümü atla; `minSupportedVersion` altında zorunlu | ✅ |
| O3 | Yalnızca değişen bileşenler indirilir; ilerleme, hız, kalan süre; SHA-256 doğrulaması; yakalama sürerken güncelleme yok | ✅ |
| O3 | `PackWhisper.Updater`: eski dosyaları yedekler, yenilerini kurar, uygulamayı yeniden açar, hata olursa geri alır; açılışta "Yenilikler" | ✅ |
| — | Kurulum sihirbazı (10 adım): dil, lisans + gizlilik, kurulum türü, bileşenler (canlı toplam + tahmini süre), konum (boş alan kontrolü, tüm kullanıcılar / yalnızca ben), seçenekler, Npcap, özet, ilerleme (iptal = geri alma), bitiş | ✅ derleniyor, Windows'ta denenmedi |
| — | Kurulum kendi sürümünü kontrol eder ve kendini günceller; internet yoksa çevrimdışı paketi önerir | ✅ |
| — | Mevcut kurulumda Güncelle / Onar / Bileşen ekle-kaldır / Kaldır; Uygulamalar ve Özellikler kaydı; kaldırırken "Ayarlarımı ve verilerimi de sil"; Npcap'e dokunulmaz | ✅ |
| H5 | Taşınabilir ZIP (`portable.flag`, veriler `data\` içinde, kendini güncelleyebilir) ve çevrimdışı tam paket | ✅ |
| — | GitHub Actions sürüm iş akışı (`v*` etiketi) + `manifest.json`; isteğe bağlı kod imzalama | ✅ — ayrıntılar [docs/RELEASE.md](docs/RELEASE.md) |

## Aşama 1'de neler var

| ID | Özellik | Durum |
|---|---|---|
| O1 | Eklenti mimarisi iskeleti: `IProtocolDissector`, `IInsightAnalyzer`, `plugins/` klasöründen DLL yükleme; yerleşik çözücüler de eklenti | ✅ iskelet |
| A1 | Canlı yakalama (Npcap + SharpPcap), kullanıcı dostu arayüz adları, IP ve etkinlik göstergesi, internete çıkan arayüzün otomatik seçimi, başlat/duraklat/durdur | ✅ |
| A2 | `.pcap` / `.pcapng` açma (düğme veya sürükle-bırak), ilerleme çubuğu ve iptal; dosya diske kopyalanmadan akış halinde okunur | ✅ |
| A7 | Ethernet II (+VLAN), BSD loopback, IPv4, IPv6 (+uzantı başlıkları), TCP (+seçenekler), UDP çözücüleri | ✅ temel |
| H2 | Npcap kurulu mu / sürümü yeterli mi / "yalnızca yönetici" modunda mı kontrolü; Türkçe yönlendirme, yönetici olarak yeniden başlatma; Npcap yokken her şey çökmeden çalışır | ✅ |
| — | WPF + WebView2 kabuğu, `127.0.0.1` üzerinde ASP.NET Core sunucu, her açılışta rastgele erişim belirteci, SignalR ile canlı akış | ✅ |
| — | Paket listesi (sanallaştırılmış), paket katmanları ve hex dökümü | ✅ basit |
| O4 | SQLite'ta ayar profilleri altyapısı (dil, tema, tarayıcıda açma, son arayüz …) | ✅ iskelet |
| E5 | i18n: tüm metinler `content/i18n/{tr,en}.json` içinde, varsayılan Türkçe, anında dil değişimi | ✅ iskelet |
| — | Serilog ile dönen log dosyaları (paket içeriği asla loglanmaz), çökmede "Hata raporunu kaydet" | ✅ |
| O2 | `pwhisper` CLI: `version`, `npcap`, `read <dosya>` | ✅ başlangıç |

## Hızlı başlangıç

### Gereksinimler
- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js 20+](https://nodejs.org/) (arayüzü derlemek için)
- Canlı yakalama için [Npcap](https://npcap.com/#download) (dosya açma ve diğer özellikler Npcap olmadan da çalışır)
- Microsoft Edge WebView2 Runtime (Windows 11'de hazır gelir; yoksa uygulama arayüzü tarayıcıda açar)

### Derle ve çalıştır
```powershell
git clone https://github.com/highlvmami/packwhisper
cd packwhisper
cd frontend; npm ci; npm run build; cd ..
dotnet run --project src/PackWhisper.Desktop
```
`dotnet build` ilk derlemede arayüz eksikse `npm ci && npm run build` komutunu kendisi de çalıştırır.

### Aşama 1 kabul testi
1. Uygulamayı aç; üst çubuktan arayüzünü seç (internete çıkan arayüz zaten seçili gelir) ve **Başlat**'a bas.
2. Tarayıcıda bir siteye gir. Listede `SYN` → `SYN-ACK` → `ACK` rozetli üç paketi göreceksin; bir satıra tıklayınca katmanlar ve baytlar açılır.
3. **Dosya aç** ile (veya pencereye sürükleyerek) `tests/fixtures/tcp-http-ipv4.pcap` dosyasını aç.
4. Npcap'i kaldırırsan uygulama çökmez; üstte indirme yönlendirmesi çıkar ve dosya açma çalışmaya devam eder.
5. `dotnet test` ve `cd frontend; npm test` geçer.

### CLI
```powershell
dotnet run --project src/PackWhisper.Cli -- read tests/fixtures/tcp-http-ipv4.pcap
dotnet run --project src/PackWhisper.Cli -- npcap
```

## Mimari

```mermaid
flowchart LR
  subgraph Sources["IPacketSource"]
    Live["Canlı (Npcap)"]
    File["pcap / pcapng"]
    Demo["Demo (Aşama 14)"]
  end
  Sources --> Raw["RawPacket"]
  Raw --> Pipe["Çözücü zinciri<br/>(eklentiler)"]
  Pipe --> Info["PacketInfo"]
  Info --> Store["PacketStore<br/>(yalnızca bellek)"]
  Info --> Track["ConnectionTracker → NetEvent<br/>(Aşama 3)"]
  Track --> Analyzers["Analizörler, görevler, rozetler"]
  Info --> Hub["SignalR (50 ms gruplar)"]
  Hub --> UI["TypeScript arayüz<br/>WebView2 içinde"]
```

- **Core paketin nereden geldiğini bilmez.** Canlı yakalama, dosya, demo ve testler aynı `IPacketSource` arayüzünü kullanır.
- **Yerleşik çözücüler de eklentidir.** `PackWhisper.Dissectors` yalnızca `PackWhisper.Plugin.Abstractions`'a bağlıdır; üçüncü taraf eklentiler de aynı arayüzle yazılır.
- **Her alan baytlarıyla birlikte gelir.** `ProtocolField` mutlak bayt ofseti taşır; paket soğanı (C2) ve hex görünümü (C9) bunun üzerine kurulacak.

Ayrıntılar: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · Eklenti yazma: [docs/PLUGINS.md](docs/PLUGINS.md)

### Klasörler
```
src/PackWhisper.Plugin.Abstractions  Eklenti sözleşmesi (bağımlılıksız)
src/PackWhisper.Core                 Modeller, çözücü zinciri, oturum, ayar ve i18n altyapısı
src/PackWhisper.Dissectors           Yerleşik çözücüler (eklenti olarak)
src/PackWhisper.Capture              Npcap/SharpPcap canlı yakalama, saf C# pcap/pcapng okuyucu
src/PackWhisper.Server               127.0.0.1 ASP.NET Core API + SignalR, SQLite ayarlar, loglama
src/PackWhisper.Desktop              WPF + WebView2 ana pencere
src/PackWhisper.Cli                  pwhisper komut satırı aracı
src/PackWhisper.{Insights,Simulation,Tools,Learning,Updater,Installer}  Sonraki aşamaların iskeletleri
frontend/                            TypeScript + Vite arayüz (çıktı Server/wwwroot'a gider)
content/i18n/                        Türkçe / İngilizce metinler
tests/                               xUnit testleri + fixtures (betikle üretilmiş küçük pcap'ler)
scripts/                             Fixture ve simge üretim betikleri
```

### Marka tek noktadan
Uygulama adı, yayımcı ve sürüm `Directory.Build.props` içindeki `PwProductName`, `PwPublisher`,
`PwVersion` özelliklerinden gelir; logo `assets/branding/` klasöründedir. İsim değişirse yalnızca bu
dosyalar değişir (`scripts/make_icon.py` .ico dosyasını yeniden üretir).

## Testler

```powershell
dotnet test                     # Core, Dissectors, Capture, Server, Deployment, Simulation, Tools
cd frontend; npm test           # Vitest: biçimlendirme, i18n, hex dökümü
python scripts/fixtures/make_fixtures.py   # tests/fixtures dosyalarını yeniden üretir
```

Aşama 2 sonunda: **134 .NET testi** ve **11 Vitest testi** geçiyor. Önemli olanlar:
- `CaptureFileTests.Pcap_handshake_shows_syn_synack_ack_in_order` — kabul kriterinin otomatik hali.
- `ServerTests` — gerçek sunucuyu rastgele portta başlatır; belirteçsiz istek 401, yabancı Host başlığı 403 (DNS rebinding), başlatma URL'si HttpOnly + SameSite=Strict çerez, dosya yükleme ve ayarlar.
- `NpcapStatusEvaluatorTests` — kurulu değil / eski / yalnızca yönetici / yüklenemedi durumları.

Fixture'lar belgeleme için ayrılmış adres aralıklarını (192.0.2.0/24, 198.51.100.0/24, 2001:db8::/32) kullanır; kişisel veri içermez.

## Güvenlik ve gizlilik
- Paket içerikleri **hiçbir zaman** veritabanına veya loglara yazılmaz; yalnızca oturum boyunca bellekte tutulur (H3).
- Yerel sunucu yalnızca `127.0.0.1`'e bağlanır; her açılışta 256 bit rastgele belirteç üretilir; Host/Origin denetimi DNS rebinding'e karşı korur.
- Promiscuous mod kapalıdır: yalnızca bu bilgisayarın kendi trafiği dinlenir.
- Telemetri yoktur. Ayrıntılar: [PRIVACY.md](PRIVACY.md)

## Bilinen sınırlamalar
- Aşama 1'de TCP sıra numaraları **ham** gösterilir; ders kitabındaki gibi göreli numaralar (`seq=0`) bağlantı takibiyle Aşama 3'te gelir.
- Uygulama katmanı (DNS, TLS, HTTP …) çözücüleri Aşama 3'te; şimdilik yükler "Data" olarak görünür.
- Duraklatma canlı yakalamada paketleri atar (sayısı durum çubuğunda gösterilir); dosya okumada hiçbir şey kaybolmaz.
- Bellek sınırı (halka tampon, A6) Aşama 5'te; şimdilik uzun yakalamalar belleği büyütür.
- Paket listesi arayüzde son 5.000 satırı tutar (ayarlanabilir); tüm paketler sunucu belleğinde durur.
- Npcap'in asgari sürümü şimdilik 1.70; sürümler `manifest.json` içindeki `npcap.minVersion` ile duyurulur.

## Yol haritası
1. ✅ İskelet ve yakalama
2. Güncelleme ve kurulum altyapısı (GitHub Actions, manifest, Updater, WPF kurulum sihirbazı, portable ZIP)
3. Protokol çözümleme (B1–B10)
4. Ana arayüz ve temel görselleştirme (C1, C2, C9, G1–G3, G6, E1, H1)
5. Yakalama ileri özellikleri (A3–A6, G4)
6. Grafikler ve harita (C3–C8, G5, H6)
7. Analizler (F1–F5, N1–N5)
8. Laboratuvar I (D1–D7)
9. Laboratuvar II (K1–K6)
10. Ağ araçları (J1–J6)
11. Öğrenme (E2–E5)
12. Oyunlaştırma ve CTF (L1–L4)
13. Sınıf ve paylaşım (M1–M4)
14. CLI, eklentiler ve cila (O2, O1, O4, I1, I2)

## Lisanslar
Kullanılan kütüphaneler ve lisansları: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
Npcap'in lisansı uygulamayla birlikte dağıtılmasına izin vermediği için Npcap pakete dahil edilmez;
kullanıcı resmi siteden kendisi kurar.
