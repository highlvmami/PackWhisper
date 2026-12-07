<p align="center">
  <img src="docs/images/banner.png" alt="PackWhisper: ağ trafiğini ders kitabı gibi anlatan görselleştirici" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe"><b>⬇️ Kurulum sihirbazını indir (Windows, ~0,7 MB)</b></a>
  &nbsp;·&nbsp;
  <a href="#-özellikler">Özellikler</a>
  &nbsp;·&nbsp;
  <a href="#-ekran-görüntüleri">Ekran görüntüleri</a>
  &nbsp;·&nbsp;
  <a href="#-gizlilik-ve-güvenlik">Gizlilik</a>
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest"><img alt="Son sürüm" src="https://img.shields.io/github/v/release/highlvmami/PackWhisper?label=s%C3%BCr%C3%BCm&color=3b82f6" /></a>
  <a href="https://github.com/highlvmami/PackWhisper/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/highlvmami/PackWhisper/actions/workflows/ci.yml/badge.svg" /></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0ea5e9" />
  <img alt=".NET 8" src="https://img.shields.io/badge/.NET-8-512bd4" />
  <img alt="Dil" src="https://img.shields.io/badge/aray%C3%BCz-T%C3%BCrk%C3%A7e%20%7C%20English-22c55e" />
</p>

**PackWhisper**, bilgisayarının gerçek ağ trafiğini yakalayıp Kurose & Ross'taki çizimler gibi
anlaşılır hâle getiren, öğrenci dostu bir ağ görselleştiricisi ve laboratuvarıdır.
Bir siteye girdiğinde TCP el sıkışmasını oklarla, bir paketin katmanlarını iç içe bir soğan gibi,
her alanın ne işe yaradığını da sade bir Türkçeyle görürsün. Paket içeriği hiçbir yere kaydedilmez,
telemetri yoktur, her şey kendi bilgisayarında kalır.

> [!NOTE]
> Proje 14 aşamada geliştiriliyor; şu an **Aşama 5 / 14** tamam (yakalama ileri özellikleri).
> Sıradaki aşama profesyonel arayüz (menü çubuğu, sağ tık menüleri, komut paleti). Ayrıntılar [yol haritasında](#️-yol-haritası).

## ✨ Özellikler

- 🎯 **Ok diyagramı (C1):** Her bağlantı istemci ve sunucu çizgileri arasında, ders kitabındaki gibi oklarla çizilir: `SYN seq=0`, `ACK ack=1`, `[Yeniden gönderim]`. Uzun veri dizileri özetlenir, tek tıkla açılır.
- 🧅 **Paket soğanı + hex (C2, C9):** Ethernet → IP → TCP → HTTP katmanları iç içe renkli kutular olarak açılır. Bir alana tıkla, hex görünümünde baytları yanar; bir bayta tıkla, ait olduğu alan seçilir.
- 💡 **"Bu ne demek?" paneli (E1):** Seçtiğin paket, alan, olay veya bağlantının sade bir açıklaması, neden önemli olduğu ve Kurose & Ross'taki bölümü.
- 🔎 **Kolay filtre (G1):** `dns`, `port:443`, `host:google.com`, `event:retransmission`, `!` ve `or`. Hazır filtreler menüsü var, hatalı ifadede neyin yanlış olduğunu söyler.
- ⏯️ **Zaman yolculuğu (G2):** Yakalamayı 0,25x ile 2x arasında yeniden oynat, adım adım ilerle, paket yoğunluğu çizelgesinde sürükle, "canlıya dön".
- 🧠 **Protokolleri anlar (B1–B10):** TCP durum makinesi ve göreli seq/ack, DNS sorgu-cevap eşleme ve IP → alan adı, TLS ClientHello (SNI, ALPN), QUIC, şifresiz HTTP, ARP, ICMP, DHCP. Yeniden gönderim, yinelenen ACK, sıfır pencere ve RTT kendiliğinden işaretlenir.
- 📂 **Canlı yakalama veya dosya (A1, A2):** Npcap ile canlı yakala ya da `.pcap` / `.pcapng` dosyasını sürükle-bırak. Npcap yoksa uygulama çökmez, dosya açma çalışmaya devam eder.
- 🪪 **Hangi uygulama konuşuyor? (A5):** Her bağlantının yanında onu açan uygulamanın adı ve simgesi; uygulamaya göre gruplama ve `app:chrome` filtresi.
- 🎚️ **Yakalama filtresi (A4):** `tcp port 443` gibi BPF filtreleri ve hazır şablonlar, "Sadece bu uygulama" dahil. Hatalı filtrede neyin yanlış olduğunu söyler.
- 💾 **Kaydet ve paylaş (A3, G4, P11):** Paketleri Wireshark'ın açtığı pcap/pcapng olarak dışa aktar (tümü, filtreye uyanlar ya da tek bağlantı). Paketlere ve bağlantılara yer işareti ve not ekle (B tuşu); notlar pcapng'de paket yorumu olur. Her şeyi tek bir `.pwsession` dosyasına kaydedip kaldığın yerden devam et.
- ♾️ **Saatlerce yakala (A6):** Halka tampon, bellek sınırı (varsayılan 500 MB) dolunca en eski paketleri atar; durum çubuğu tampon kullanımını gösterir.
- 🔄 **Kendini günceller (O3):** Açılışta yeni sürümü kontrol eder, yalnızca değişen bileşenleri indirir, SHA-256 ile doğrular, sorun çıkarsa eski hâline döner.
- 🌗 **Koyu / açık tema (G3), klavye kısayolları (G6), Türkçe ve İngilizce arayüz (E5).**
- 🧩 **Eklenti mimarisi (O1):** Yerleşik çözücüler de eklentidir; kendi protokol çözücünü aynı arayüzle yazabilirsin ([docs/PLUGINS.md](docs/PLUGINS.md)).

## 🖼️ Ekran görüntüleri

<table>
  <tr>
    <td width="50%"><img src="docs/images/arrows.png" alt="Ok diyagramı" /><p align="center"><b>Ok diyagramı:</b> el sıkışmadan kapanışa bir HTTP bağlantısı</p></td>
    <td width="50%"><img src="docs/images/onion.png" alt="Paket soğanı ve hex" /><p align="center"><b>Paket soğanı + hex:</b> alan ve baytlar birlikte vurgulanır</p></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/packets.png" alt="Paket listesi" /><p align="center"><b>Paket listesi:</b> filtre, olay rozetleri, zaman çizelgesi</p></td>
    <td width="50%"><img src="docs/images/light.png" alt="Açık tema" /><p align="center"><b>Açık tema:</b> üst çubuktan tek tıkla</p></td>
  </tr>
</table>

## ⬇️ Kurulum

1. **[PackWhisper-Setup.exe](https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe)** dosyasını indir (yaklaşık 0,7 MB).
2. Çalıştır. Sihirbaz önce kendi sürümünü kontrol eder, sonra seçtiğin bileşenleri GitHub'dan indirip doğrular ve kurar. Yalnızca seçtiklerin iner.
3. Canlı yakalama için sihirbaz seni [Npcap](https://npcap.com/#download) sayfasına yönlendirir. Npcap'in lisansı birlikte dağıtılmasına izin vermediği için onu sen kurarsın; dosya açma Npcap olmadan da çalışır.
4. PackWhisper'ı başlat menüsünden aç. Her açılışta yeni sürüm var mı diye bakar ve varsa tek tıkla günceller.

Sihirbazı yeniden çalıştırınca **Güncelle / Onar / Bileşen ekle-kaldır / Kaldır** seçenekleri çıkar.

**Diğer seçenekler** ([son sürüm sayfası](https://github.com/highlvmami/PackWhisper/releases/latest)):
- `PackWhisper-Portable-x.y.z.zip`: kurulum gerektirmez, verilerini kendi `data\` klasöründe tutar ve kendini güncelleyebilir.
- `PackWhisper-Offline-x.y.z.zip`: internet olmayan bilgisayarlar için tüm bileşenleri içeren tam paket.

**Gereksinimler:** Windows 10 veya 11 (x64). Sihirbaz Windows'ta hazır gelen .NET Framework 4.8 ile çalışır; uygulamanın ihtiyaç duyduğu her şey indirilen paketin içindedir. Arayüz Microsoft Edge WebView2 ile açılır (Windows 11'de hazır gelir, yoksa varsayılan tarayıcında açılır).

> [!NOTE]
> Sürümler henüz kod imzalı değil. Windows SmartScreen "Windows bilgisayarınızı korudu" derse **Ek bilgi → Yine de çalıştır**'a tıkla.

## 🛠️ Geliştirme

**Gerekenler:** [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), [Node.js 20+](https://nodejs.org/), canlı yakalama için [Npcap](https://npcap.com/#download).

```powershell
git clone https://github.com/highlvmami/PackWhisper
cd PackWhisper
cd frontend; npm ci; npm run build; cd ..
dotnet run --project src/PackWhisper.Desktop
```

`dotnet build` ilk derlemede arayüz eksikse `npm ci && npm run build` komutunu kendisi çalıştırır.

**Testler:**

```powershell
dotnet test                   # 206 test: çözücüler, bağlantı takibi, halka tampon, dışa aktarma, oturum dosyası, sunucu, güncelleme
cd frontend; npm test         # 49 test: filtre, ok diyagramı, soğan↔hex, oynatma, kısayollar, yer işaretleri
```

Test dosyaları (`tests/fixtures`) belgeleme için ayrılmış adres aralıklarını kullanır ve betikle üretilir (`python scripts/fixtures/make_fixtures.py`); kişisel veri içermez.

**Komut satırı:** `dotnet run --project src/PackWhisper.Cli -- read tests/fixtures/tcp-http-ipv4.pcap`

<details>
<summary><b>Mimari</b></summary>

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
  Info --> Track["ConnectionTracker → NetEvent"]
  Track --> Analyzers["Analizörler, görevler, rozetler"]
  Info --> Hub["SignalR (50 ms gruplar)"]
  Hub --> UI["TypeScript arayüz<br/>WebView2 içinde"]
```

- **Core paketin nereden geldiğini bilmez.** Canlı yakalama, dosya, demo ve testler aynı `IPacketSource` arayüzünü kullanır.
- **Her alan baytlarıyla gelir.** `ProtocolField` mutlak bayt ofseti taşır; paket soğanı ve hex görünümü bunun üstüne kurulu.
- **Yoğun trafikte arayüz donmaz (H1).** Sunucu her 50 ms'de bir grup gönderir; saniyede 10.000 satırın üstünde sıradan paketler örneklenir, el sıkışma, RST ve sorunlu paketler asla atlanmaz.

| Klasör | İçerik |
|---|---|
| `src/PackWhisper.Core` | Modeller, çözücü zinciri, oturum, ayar ve i18n altyapısı |
| `src/PackWhisper.Dissectors` | Yerleşik protokol çözücüleri (eklenti olarak) |
| `src/PackWhisper.Capture` | Npcap/SharpPcap canlı yakalama, saf C# pcap/pcapng okuyucu |
| `src/PackWhisper.Server` | `127.0.0.1` üzerinde ASP.NET Core API + SignalR, SQLite ayarlar |
| `src/PackWhisper.Desktop` | WPF + WebView2 ana pencere |
| `src/PackWhisper.Installer` | 0,7 MB kurulum sihirbazı (.NET Framework 4.8) |
| `src/PackWhisper.Updater` | Güncellemeyi uygulayan, hata olursa geri alan yardımcı |
| `frontend/` | TypeScript + Vite arayüz |
| `content/` | Arayüz metinleri ve "Bu ne demek?" açıklamaları (Türkçe / İngilizce) |

Ayrıntılar: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · Sürüm çıkarma: [docs/RELEASE.md](docs/RELEASE.md)
</details>

## 🗺️ Yol haritası

| # | Aşama | Özellikler | Durum |
|---|---|---|---|
| 1 | İskelet ve yakalama | O1, A1, A2, A7, H2, O4, E5, O2 | ✅ |
| 2 | Güncelleme ve kurulum | O3, H5, kurulum sihirbazı | ✅ |
| 3 | Protokol çözümleme | B1–B10 | ✅ |
| 4 | Ana arayüz ve temel görselleştirme | C1, C2, C9, G1–G3, G6, E1, H1 | ✅ |
| 5 | Yakalama ileri özellikleri | A3–A6, G4, P11 | ✅ |
| 6 | Profesyonel arayüz | P9, P10, P12–P17 | ⏳ sırada |
| 7 | Grafikler ve harita | C3–C8, G5, H6 | |
| 8 | Analizler | F1–F5, N1–N5, P5–P8 | |
| 9 | Laboratuvar I | D1–D7 | |
| 10 | Laboratuvar II | K1–K6 | |
| 11 | Ağ araçları | J1–J6 | |
| 12 | Öğrenme | E2–E5 | |
| 13 | Sınıf ve paylaşım | M1–M4 | |
| 14 | CLI, eklentiler ve cila | O2, O1, O4, I1, I2, P4, P18–P22 | |

<details>
<summary><b>P grubu: profesyonel cila</b></summary>

| ID | Özellik |
|---|---|
| P4 | winget paketi (`winget install PackWhisper`) |
| P5 | Wireshark tarzı filtre: `ip.addr == 1.2.3.4`, `tcp.flags.syn == 1`, `&&`, `\|\|` |
| P6 | Akışı takip et: bir TCP/UDP konuşmasının tamamı metin veya hex olarak |
| P7 | İstatistikler menüsü: Konuşmalar, Uç noktalar, Protokol hiyerarşisi, Paket boyutları |
| P8 | Uzman bilgisi: tüm uyarı ve hatalar seviyeli tek listede |
| P9 | Renklendirme kuralları |
| P10 | Sütun düzenleyici |
| P11 | Notlar pcapng'ye paket yorumu olarak ✅ |
| P12 | Klasik menü çubuğu ve ikon seti |
| P13 | Sağ tık menüleri |
| P14 | Ctrl+K komut paleti |
| P15 | Paneller: boyutlandırma, gizleme, düzenin hatırlanması |
| P16 | Başlangıç ekranı ve son açılan dosyalar |
| P17 | Erişilebilirlik ve yüksek DPI |
| P18 | Performans ölçümü (5.000 / 20.000 paket/sn, 1 GB dosya) |
| P19 | Kod kapsamı, CodeQL, Dependabot |
| P20 | Kullanıcı kılavuzu sitesi |
| P21 | CONTRIBUTING, SECURITY.md, şablonlar |
| P22 | İngilizce README |
</details>

Her sürümün değişiklikleri: [docs/changelog](docs/changelog).

<details>
<summary><b>Bilinen sınırlamalar</b></summary>

- TLS ve QUIC içerikleri şifrelidir; yalnızca el sıkışma bilgileri gösterilir. HTTP/2 ve HTTP/3 çerçeveleri çözülmez.
- Yakalama bir bağlantının ortasından başladıysa göreli numaralar ilk görülen bayttan sayılır ve bazı HTTP/TLS mesajları kaçabilir.
- Duraklatma canlı yakalamada paketleri atar (sayısı durum çubuğunda görünür); dosya okumada hiçbir şey kaybolmaz.
- Halka tampon dolunca en eski paketler ve onlara ait olaylar bellekten atılır; bağlantı özetleri kalır, dışa aktarma yalnızca bellekteki paketleri kapsar.
- Uygulama eşleme (A5) Windows'un bağlantı tablosunu saniyede bir okur. Açılıp hemen kapanan bağlantılar bazen yakalanamaz ve "Bilinmeyen uygulama" olarak görünür. Dosyalarda uygulama bilgisi yoktur.
- "Sadece bu uygulama" yakalama filtresi uygulamanın o anki portlarından yazılır; uygulama sonradan yeni bağlantı açarsa o bağlantı yakalanmaz.
- Npcap için asgari sürüm 1.70.
- Kurulum sihirbazı ve güncelleyici henüz kod imzalı değil.
</details>

## 🔒 Gizlilik ve güvenlik

- **Paket içerikleri hiçbir zaman** veritabanına veya loglara yazılmaz; yalnızca oturum boyunca bellekte tutulur. Tek istisna, ileride gelecek pcap dışa aktarımı olacak; o da senin isteğinle ve önce bir uyarıyla yapılır.
- Yerel sunucu yalnızca `127.0.0.1`'e bağlanır, her açılışta rastgele bir erişim belirteci üretir ve DNS rebinding'e karşı Host/Origin denetimi yapar.
- Promiscuous mod kapalıdır: yalnızca bu bilgisayarın kendi trafiği görülür.
- Telemetri yoktur. Ağ bağlantısı yalnızca sürüm kontrolü ve güncelleme indirmek için GitHub'a yapılır, bu da ayarlardan kapatılabilir.
- Npcap asla sessizce kurulmaz veya pakete eklenmez.

Ayrıntılar: [PRIVACY.md](PRIVACY.md)

## 📜 Lisanslar

Kullanılan kütüphaneler ve lisansları: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
Npcap, [Npcap lisansı](https://npcap.com/oem/redist.html) gereği uygulamayla birlikte dağıtılmaz; kullanıcı resmi siteden kendisi kurar.

<p align="center"><sub>PackWhisper · <a href="https://github.com/highlvmami">highlvmami</a></sub></p>
