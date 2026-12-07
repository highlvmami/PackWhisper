<p align="center"><img src="assets/branding/logo-256.png" width="96" alt="PackWhisper logo" /></p>

<h1 align="center">PackWhisper</h1>
<p align="center"><b>Eğitsel ağ trafiği görselleştirici ve ağ laboratuvarı</b><br/>
<i>An educational, student-friendly Wireshark + network lab for Windows</i></p>

---

PackWhisper bilgisayarın gerçek ağ trafiğini yakalar ve Kurose & Ross'taki çizimler gibi
anlaşılır hale getirmeyi hedefler: protokolleri katman katman açıklar, TCP tıkanıklık
kontrolü/yönlendirme/NAT gibi konuları simülasyonlarla öğretir, yerleşik ağ araçları,
görevler, mini CTF ve hoca modu içerir.

> **Durum:** Aşama 4 / 14 — ana arayüz ve temel görselleştirme. Tam yol haritası aşağıda.

## İçindekiler
- [Aşama 4'te neler var](#aşama-4te-neler-var)
- [Aşama 3'te neler var](#aşama-3te-neler-var)
- [Aşama 2'de neler var](#aşama-2de-neler-var)
- [Aşama 1'de neler var](#aşama-1de-neler-var)
- [Hızlı başlangıç](#hızlı-başlangıç)
- [Mimari](#mimari)
- [Testler](#testler)
- [Güvenlik ve gizlilik](#güvenlik-ve-gizlilik)
- [Bilinen sınırlamalar](#bilinen-sınırlamalar)
- [Yol haritası](#yol-haritası)
- [Lisanslar](#lisanslar)

## Aşama 4'te neler var

| ID | Özellik | Durum |
|---|---|---|
| — | Pencere düzeni: üst çubuk, sol bağlantı listesi, sekmeli orta alan, sağda "Bu ne demek?", altta zaman çizelgesi, durum çubuğu | ✅ |
| — | Bağlantı listesi: alan adı veya IP:port, durum rozeti, protokol rozetleri, veri miktarı, uygulamaya / alan adına göre gruplama | ✅ (uygulama adı A5 ile Aşama 5'te) |
| H1 | Sunucu paketleri, olayları ve değişen bağlantıları 50 ms gruplar hâlinde gönderir; saniyede 10.000 satırın üstünde sıradan paketleri örnekler, el sıkışma/RST/sorunlu paketleri asla atlamaz | ✅ (5.000 paket/sn ölçümü Aşama 14'te) |
| C1 | Animasyonlu ok diyagramı: istemci/sunucu çizgileri, `SYN seq=0`, `ACK ack=1`, `[Yeniden gönderim]` etiketleri, spec renkleri, uzun veri dizilerini özetleme/açma, yakınlaştırma | ✅ |
| C2 | Paket soğanı: iç içe renkli katman kutuları, her alanın adı, değeri, kısa açıklaması ve Kurose bölümü | ✅ |
| C9 | Hex görünümü, C2 ile çift yönlü vurgulama | ✅ |
| G1 | Görüntüleme filtresi: `dns`, `port:443`, `host:google.com`, `ip:`, `app:`, `event:retransmission`, `!`, `or`; hazır filtreler; hatalı ifadede açıklama | ✅ |
| G2 | Oynat/duraklat, 0,25x–2x, ileri/geri adım, sürüklenebilir zaman ekseni (paket yoğunluğu histogramı), "canlıya dön" | ✅ |
| G3 | Koyu (varsayılan) / açık / sistemi takip et, üst çubuktan tek tıkla | ✅ |
| G6 | Klavye kısayolları ve `?` listesi | ✅ |
| E1 | "Bu ne demek?" paneli; içerik `content/explain/tr.json` ve `en.json` içinde | ✅ |

Grafikler, Harita, Ağ grafiği ve Analizler sekmeleri şimdilik "Aşama 6/7'de geliyor" yazar.

## Aşama 3'te neler var

| ID | Özellik | Durum |
|---|---|---|
| B1 | TCP bağlantı takibi: iki uç için tam durum makinesi (LISTEN … TIME_WAIT, eşzamanlı kapanış dahil), göreli seq/ack, ortasından yakalanan bağlantılar | ✅ |
| B2 | DNS: sorgu/cevap eşleme ve süre, A/AAAA/CNAME/MX/TXT/NS/PTR/SOA, NOERROR/NXDOMAIN/SERVFAIL, TTL, sıkıştırılmış adlar; **IP → alan adı** eşlemesi bağlantılarda ve paket listesinde | ✅ |
| B3 | TLS: ClientHello (SNI, sürüm, şifre takımları, ALPN) ve ServerHello; iki segmente bölünmüş hello'lar akış birleştirmeyle okunur; içerik çözülmez | ✅ |
| B4 | QUIC tespiti (UDP 443), uzun başlıktan sürüm (v1/v2), akış başına tek olay | ✅ |
| B5 | Şifresiz HTTP/1.x: TCP akışından istek/yanıt birleştirme, Content-Length ve chunked gövde, başlıklar; gövde yalnızca ekranda, 4 KB önizleme | ✅ |
| B6 | ARP istek/cevap eşleme ("192.168.1.1 kimde?") | ✅ |
| B7 | ICMP ve ICMPv6: echo eşleme ve süre, time exceeded, destination unreachable (alıntılanan paketin hedefiyle) | ✅ |
| B8 | DHCP DORA: verilen IP, ağ geçidi, DNS sunucuları, kira süresi | ✅ |
| B9 | Yeniden gönderim, hızlı yeniden gönderim, yinelenen ACK, sıra dışı segment, sıfır pencere, pencere güncellemesi, RST | ✅ |
| B10 | RTT: el sıkışma RTT'si ve segment-ACK eşlemesiyle örnekler (Karn kuralı), bağlantı başına ortalama/min/maks | ✅ (grafik Aşama 6'da) |
| O1 | Akış çözümleyicileri (`IStreamAnalyzer`) de eklenti; uygulama mesajları `PacketFacts.Messages` ile olaylara dönüşür | ✅ |

Sunucu API'si: `/api/connections`, `/api/connections/{key}`, `/api/events?kind=&connection=`, `/api/names`.
Paket listesi artık göreli seq/ack gösterir, sorunlu paketleri turuncu işaretler ("[Yeniden gönderim]") ve hedefin alan adını yazar.
Bağlantı listesi, ok diyagramı ve olay paneli Aşama 4'te bu verileri kullanacak.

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
cd frontend; npm test           # Vitest: biçimlendirme, i18n, filtre, ok diyagramı, soğan/hex, oynatma, kısayollar
python scripts/fixtures/make_fixtures.py   # tests/fixtures dosyalarını yeniden üretir
```

Aşama 4 sonunda: **179 .NET testi** ve **43 Vitest testi** geçiyor (filtre, ok diyagramı, soğan↔hex eşlemesi, oynatma, kısayollar, açıklama içeriğinin iki dilde eksiksizliği, H1 örnekleme). Önemli olanlar:
- `ConnectionTrackingTests` — el sıkışma ve dört yönlü kapanış durumları, eşzamanlı kapanış, RST, yeniden gönderim, 3 yinelenen ACK + hızlı yeniden gönderim, sıra dışı segment, sıfır pencere, RTT istatistikleri, bölünmüş TLS ClientHello, HTTP birleştirme, DNS → alan adı.
- `ProtocolMixFixtureTests` — `protocol-mix.pcap` içindeki tüm protokollerin olaylarını uçtan uca doğrular.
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
- TLS ve QUIC içerikleri şifrelidir; yalnızca el sıkışma meta verisi gösterilir. HTTP/2 ve HTTP/3 çerçeveleri çözülmez.
- Yakalama bir bağlantının ortasından başladıysa göreli numaralar ilk görülen bayttan sayılır ve HTTP/TLS mesajları kaçabilir.
- QUIC'te el sıkışmanın ayrıntıları (SNI dahil) şifreli Initial paketinde olduğu için şimdilik yalnızca sürüm gösterilir.
- Duraklatma canlı yakalamada paketleri atar (sayısı durum çubuğunda gösterilir); dosya okumada hiçbir şey kaybolmaz.
- Bellek sınırı (halka tampon, A6) Aşama 5'te; şimdilik uzun yakalamalar belleği büyütür.
- Çok yoğun trafikte (saniyede 10.000 paketin üstü) listede sıradan paketler örneklenir; durum çubuğu kaç satırın atlandığını gösterir.
- Paket listesi arayüzde son 5.000 satırı tutar (ayarlanabilir); tüm paketler sunucu belleğinde durur.
- Npcap'in asgari sürümü şimdilik 1.70; sürümler `manifest.json` içindeki `npcap.minVersion` ile duyurulur.

## Yol haritası
1. ✅ İskelet ve yakalama
2. ✅ Güncelleme ve kurulum altyapısı (GitHub Actions, manifest, Updater, WPF kurulum sihirbazı, portable ZIP)
3. ✅ Protokol çözümleme (B1–B10)
4. ✅ Ana arayüz ve temel görselleştirme (C1, C2, C9, G1–G3, G6, E1, H1)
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
