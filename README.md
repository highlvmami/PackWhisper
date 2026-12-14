<p align="center">
  <img src="docs/images/banner.png" alt="PackWhisper: ağ trafiğini ders kitabı gibi anlatan görselleştirici" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe"><b>Kurulum sihirbazını indir (Windows, ~0,7 MB)</b></a>
  &nbsp;·&nbsp;
  <a href="#özellikler">Özellikler</a>
  &nbsp;·&nbsp;
  <a href="#ekran-görüntüleri">Ekran görüntüleri</a>
  &nbsp;·&nbsp;
  <a href="#gizlilik-ve-güvenlik">Gizlilik</a>
  &nbsp;·&nbsp;
  <a href="README.en.md">English</a>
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
> Proje 14 aşamada geliştirildi ve ek özelliklerle 15. aşamaya taşındı. Son sürüm 0.14.0, 0.15.0 hazırlanıyor. Ayrıntılar [yol haritasında](#yol-haritası).

## Özellikler

### Görselleştirme

- Her bağlantı, ders kitabındaki gibi istemci ve sunucu çizgileri arasında oklarla çizilir (`SYN seq=0`, `ACK ack=1`, yeniden gönderimler). Uzun veri dizileri özetlenir, tıklayınca açılır.
- Bir paketin katmanları (Ethernet, IP, TCP, HTTP) iç içe kutular olarak gösterilir. Bir alana tıklayınca hex görünümünde ilgili baytlar vurgulanır, bir bayta tıklayınca da ait olduğu alan seçilir.
- "Bu ne demek?" paneli seçili paketin, alanın ya da bağlantının ne olduğunu, neden önemli olduğunu ve Kurose & Ross'ta hangi bölümde anlatıldığını yazar.
- Yakalamayı 0,25x ile 2x arasında yeniden oynatabilir, adım adım ilerleyebilir, paket yoğunluğu çizelgesinde istediğin ana gidebilirsin.
- Seq/ACK grafiği (tcptrace tarzı) SACK bloklarını ve yeniden gönderimleri gösterir. Hız grafiği yön ve uygulamaya göre, protokol dağılımı halka grafikle çizilir. Kayan pencere görünümü gönderilmiş, yoldaki ve gönderilebilir baytları gösterir (pencere ölçeği uygulanmadığı için tahmindir).
- Dünya haritası bağlantıların ülkelerini gösterir. Konum verisi bilgisayarında durur ve özel adresler hiç konumlandırılmaz. Bir de bilgisayar, uygulamalar ve sunuculardan oluşan bağlantı ağı grafiği var.
- Grafikler ve ok diyagramı PNG, SVG ya da GIF olarak dışa aktarılır. Yavaş bilgisayarlar için performans modu animasyonları ve çizim yükünü azaltır.

### Analizler

- "Kiminle konuşuyor" sayfası her uygulamanın hangi sunucularla, hangi ülkelerle ve ne kadar veriyle konuştuğunu listeler. Uygulamalar sayfası en çok veri kullananları zaman aralığına göre sıralar.
- Uyarılar sayfası port taraması, alışılmadık portlar, çok sayıda başarısız bağlantı ve rastgele ya da çok uzun DNS adlarını gösterir. Eşikler ayarlanır; her bilgilendirmenin yanında zararsız olası nedenler de yazılır. Şifresiz HTTP, FTP ve Telnet bağlantıları ayrıca listelenir, form gönderimleri vurgulanır.
- DNS geçmişi aranabilir bir tablodur. Site analizi bir sitenin açılışını DNS, TCP, TLS, ilk bayta kadar bekleme ve aktarım olarak böler ve en uzun aşamayı yorumlar; TLS altındaki aşamalar tahmindir ve öyle işaretlenir.
- Bağlantı kalitesi gecikme, titreşim, yeniden gönderim ve başarısız bağlantılardan 0-100 arası bir puan üretir. İzleyici sayfası reklam ve analiz alan adlarını uygulamaya göre sayar; liste `content/trackers/trackers.json` dosyasındandır ve veri klasöründeki aynı adlı dosya onun yerine geçer.
- İki yakalamayı karşılaştırabilirsin. Yalnızca özet bilgi tutulur, istersen küçük bir dosyaya kaydedilir.
- Wireshark tarzı filtre ifadeleri (`ip.addr == 10.0.0.0/8 && tcp.flags.syn == 1`), akışı takip et penceresi (içerik yalnızca ekranda), İstatistikler menüsü ve uzman bilgisi listesi de bu aşamada geldi.

### Laboratuvar

- Laboratuvar kipinde TCP tıkanıklık denetimini deneyebilirsin: Tahoe, Reno ve CUBIC için tıkanıklık penceresi zamana göre çizilir, yavaş başlangıç, tıkanıklıktan kaçınma ve hızlı kurtarma renkli bölgelerle gösterilir. Algoritma yarışı üçünü aynı yolda ve aynı kayıp düzeniyle karşılaştırır.
- Go-Back-N ve Selective Repeat aynı kayıplarla yan yana zaman-sıra diyagramı olarak çizilir; dur-bekle (rdt 3.0) değişen bitle gösterilir.
- Gidiş-dönüş süresi, kayıp, bant genişliği, kuyruk uzunluğu, pencere boyutu, zaman aşımı ve tohum değiştirilebilir; hazır ayarlar vardır. Bir deneyi `.pwscenario` dosyası olarak kaydedip paylaşabilirsin, aynı dosya herkeste aynı sonucu verir.
- Yönlendirmede ağı kendin çizersin (router ekle, sürükle, bağlantı çiz, maliyet ver); link state (Dijkstra) ve distance vector (Bellman-Ford) adım adım çalışır, bir bağlantıyı koparınca sonsuza sayma ve poisoned reverse görülür.
- NAT tablosunun dolmasını, switch'in MAC adreslerini öğrenmesini ve bilinmeyen hedeflere yayın yapmasını, ALOHA ile CSMA/CD'nin çarpışma ve geri çekilmesini, DNS önbelleğinin TTL ile işleyişini ve HTTP/1.1, HTTP/2, HTTP/3'ün aynı sayfayı yüklemesini (kayıpta head-of-line blocking) aynı arayüzde dener, adım adım izlersin.
- Adım adım modda her olay bir cümleyle açıklanır. Her şey simülasyondur ve öyle etiketlenir; modelin kuralları [docs/SIMULATIONS.md](docs/SIMULATIONS.md) dosyasındadır.

### Yakalama ve analiz

- Npcap ile canlı yakalama ya da sürükle-bırak ile `.pcap` / `.pcapng` açma. Npcap kurulu değilse dosya açma yine çalışır.
- TCP (durum makinesi, göreli seq/ack), DNS, TLS ClientHello (SNI, ALPN), QUIC, HTTP, ARP, ICMP ve DHCP çözülür. Yeniden gönderim, yinelenen ACK, sıfır pencere ve RTT otomatik işaretlenir.
- Her bağlantının yanında onu açan uygulamanın adı ve simgesi görünür. Uygulamaya göre gruplanabilir, `app:chrome` ile filtrelenebilir.
- Görüntüleme filtresi: `dns`, `port:443`, `host:google.com`, `event:retransmission`, `!`, `or`. Yakalama filtresi olarak BPF (`tcp port 443`) ve hazır şablonlar.
- Uzun yakalamalar için halka tampon: bellek sınırı (varsayılan 500 MB) dolunca en eski paketler atılır.

### Arayüz

- Klasik menü çubuğu (Dosya, Düzen, Görünüm, Yakala, Analiz, İstatistikler, Yardım). Alt ya da F10 ile klavyeyle de gezilir.
- Paket, bağlantı ve alan üzerinde sağ tık menüleri: filtre olarak uygula, yer işareti koy, kopyala, sütun olarak ekle.
- Ctrl+K komut paleti: komut ara, `#120` yazıp pakete git, bağlantı adıyla bağlantıya geç.
- Paket listesi sütunları düzenlenir: sütun ekle, sil, sürükleyerek genişlet, `ip.ttl` gibi herhangi bir protokol alanını sütun yap.
- Renklendirme kuralları: filtre yazımıyla kural ekle, ilk eşleşen kuralın rengi satıra verilir.
- Paneller boyutlandırılır, gizlenir ve düzen bir sonraki açılışta hatırlanır. Ctrl+= ve Ctrl+- ile arayüz büyütülür.
- Başlangıç ekranı ve son açılan dosyalar; komut satırından ya da "birlikte aç" ile verilen dosya doğrudan açılır.
- Klavye ile tam gezinme, ekran okuyucu etiketleri, odak göstergesi ve azaltılmış hareket desteği.

### Kaydetme ve paylaşma

- Paketleri Wireshark'ın açabildiği pcap/pcapng olarak dışa aktarma: tümü, filtreye uyanlar ya da tek bir bağlantı.
- Paketlere ve bağlantılara yer işareti ve not ekleme (B tuşu). Notlar pcapng dosyasında paket yorumu olarak saklanır.
- Tüm çalışmayı tek bir `.pwsession` dosyasına kaydedip sonra kaldığın yerden açma.

### Diğer

- Açılışta güncelleme kontrolü. Yalnızca değişen bileşenler indirilir, SHA-256 ile doğrulanır, sorun çıkarsa önceki sürüme dönülür.
- Koyu ve açık tema, klavye kısayolları, Türkçe ve İngilizce arayüz.
- Protokol çözücüler eklenti olarak yazılır; kendi çözücünü aynı arayüzle ekleyebilirsin ([docs/PLUGINS.md](docs/PLUGINS.md)).

## Ekran görüntüleri

<table>
  <tr>
    <td width="50%"><img src="docs/images/arrows.png" alt="Ok diyagramı" /><p align="center"><b>Ok diyagramı:</b> el sıkışmadan kapanışa bir HTTP bağlantısı</p></td>
    <td width="50%"><img src="docs/images/onion.png" alt="Paket soğanı ve hex" /><p align="center"><b>Paket soğanı + hex:</b> alan ve baytlar birlikte vurgulanır</p></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/packets.png" alt="Paket listesi" /><p align="center"><b>Paket listesi:</b> filtre, olay rozetleri, zaman çizelgesi</p></td>
    <td width="50%"><img src="docs/images/light.png" alt="Açık tema" /><p align="center"><b>Açık tema:</b> üst çubuktan tek tıkla</p></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/context-menu.png" alt="Sağ tık menüsü" /><p align="center"><b>Sağ tık menüsü:</b> filtre olarak uygula, yer işareti, kopyala</p></td>
    <td width="50%"><img src="docs/images/palette.png" alt="Komut paleti" /><p align="center"><b>Komut paleti:</b> Ctrl+K ile her komuta ulaş</p></td>
  </tr>
</table>

## Kurulum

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

## Geliştirme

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
dotnet test                   # 459 test: çözücüler, bağlantı takibi, halka tampon, dışa aktarma, oturum dosyası, ayarlar, sunucu, güncelleme
cd frontend; npm test         # 141 test: filtre, ok diyagramı, soğan↔hex, oynatma, kısayollar, yer işaretleri, komutlar, renk kuralları, sütunlar
```

Test dosyaları (`tests/fixtures`) belgeleme için ayrılmış adres aralıklarını kullanır ve betikle üretilir (`python scripts/fixtures/make_fixtures.py`); kişisel veri içermez.

**Komut satırı:** `dotnet run --project src/PackWhisper.Cli -- help` tüm komutları listeler (read, summary, stats, anonymize, merge, split, shift, convert, capture, interfaces, subnet). `read -` standart girişten pcap akışı okur (uzak makineden `ssh host "tcpdump -U -w - -i eth0" | pwhisper read -`), `capture` birden çok arayüzü ve halka dosyaları (`--ring-files`) destekler. Örnek: `... -- summary tests/fixtures/tcp-http-ipv4.pcap --json`

<details>
<summary><b>Mimari</b></summary>

```mermaid
flowchart LR
  subgraph Sources["IPacketSource"]
    Live["Canlı (Npcap)"]
    File["pcap / pcapng"]
    Demo["Demo kayıtları"]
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

## Yol haritası

| # | Aşama | Özellikler | Durum |
|---|---|---|---|
| 1 | İskelet ve yakalama | O1, A1, A2, A7, H2, O4, E5, O2 | Tamam |
| 2 | Güncelleme ve kurulum | O3, H5, kurulum sihirbazı | Tamam |
| 3 | Protokol çözümleme | B1–B10 | Tamam |
| 4 | Ana arayüz ve temel görselleştirme | C1, C2, C9, G1–G3, G6, E1, H1 | Tamam |
| 5 | Yakalama ileri özellikleri | A3–A6, G4, P11 | Tamam |
| 6 | Profesyonel arayüz | P9, P10, P12–P17 | Tamam |
| 7 | Grafikler ve harita | C3–C8, G5, H6 | Tamam |
| 8 | Analizler | F1–F5, N1–N5, P5–P8 | Tamam |
| 9 | Laboratuvar I | D1–D7 | Tamam |
| 10 | Laboratuvar II | K1–K6 | Tamam |
| 11 | Ağ araçları | J1–J6 | Tamam |
| 12 | Öğrenme | E2–E5 | Tamam |
| 13 | Paylaşım ve ek özellikler | M3, M4 ve ek maddeler | Tamam |
| 14 | CLI, eklentiler ve cila | O2, O1, O4, I1, I2, P4, P18–P22 | Tamam |
| 15 | Ek özellikler | Dosya çıkarma, TLS çözme, RTP, yeni protokoller, kayıt düzenleme, yolculuk animasyonu | Tamam |

<details>
<summary><b>P grubu: profesyonel cila</b></summary>

| ID | Özellik |
|---|---|
| P4 | winget manifesti hazır, gönderim sessiz kurulum desteğini bekliyor (docs/WINGET.md) (tamam) |
| P5 | Wireshark tarzı filtre: `ip.addr == 1.2.3.4`, `tcp.flags.syn == 1`, `&&`, `\|\|` (tamam) |
| P6 | Akışı takip et: bir TCP/UDP konuşmasının tamamı metin veya hex olarak (tamam) |
| P7 | İstatistikler menüsü: Konuşmalar, Uç noktalar, Protokol hiyerarşisi, Paket boyutları (tamam) |
| P8 | Uzman bilgisi: tüm uyarı ve hatalar seviyeli tek listede (tamam) |
| P9 | Renklendirme kuralları (tamam) |
| P10 | Sütun düzenleyici (tamam) |
| P11 | Notlar pcapng'ye paket yorumu olarak (tamam) |
| P12 | Klasik menü çubuğu ve ikon seti (tamam) |
| P13 | Sağ tık menüleri (tamam) |
| P14 | Ctrl+K komut paleti (tamam) |
| P15 | Paneller: boyutlandırma, gizleme, düzenin hatırlanması (tamam) |
| P16 | Başlangıç ekranı ve son açılan dosyalar (tamam) |
| P17 | Erişilebilirlik ve yüksek DPI (tamam) |
| P18 | Performans ölçümü: 5.000 paket/sn hedefi aşıldı (yaklaşık 19.000), 135 MB dosya ölçüldü, 1 GB dosya denenmedi (docs/PERFORMANCE.md) |
| P19 | Kod kapsamı, CodeQL, Dependabot (tamam) |
| P20 | Kullanıcı kılavuzu sitesi (tamam) |
| P21 | CONTRIBUTING, SECURITY.md, şablonlar (tamam) |
| P22 | İngilizce README (tamam) |
</details>

Her sürümün değişiklikleri: [docs/changelog](docs/changelog).

<details>
<summary><b>Bilinen sınırlamalar</b></summary>

- TLS içeriği yalnızca SSLKEYLOGFILE anahtar günlüğü yüklenirse çözülür (TLS 1.3 ve TLS 1.2 AES-GCM); QUIC içeriği çözülmez. HTTP/2 ve HTTP/3 çerçeveleri çözülmez.
- Dosya çıkarma yalnızca HTTP/1.x yanıtlarında çalışır (anahtar günlüğüyle HTTPS dahil); FTP ve SMB dosyaları çıkarılmaz.
- RTP çözümleme yalnızca G.711 sesini WAV'a çevirir; SRTP, SIP ve Wi-Fi monitör modu desteklenmez.
- Yakalama bir bağlantının ortasından başladıysa göreli numaralar ilk görülen bayttan sayılır ve bazı HTTP/TLS mesajları kaçabilir.
- Duraklatma canlı yakalamada paketleri atar (sayısı durum çubuğunda görünür); dosya okumada hiçbir şey kaybolmaz.
- Halka tampon dolunca en eski paketler ve onlara ait olaylar bellekten atılır; bağlantı özetleri kalır, dışa aktarma yalnızca bellekteki paketleri kapsar.
- Uygulama eşleme (A5) Windows'un bağlantı tablosunu saniyede bir okur. Açılıp hemen kapanan bağlantılar bazen yakalanamaz ve "Bilinmeyen uygulama" olarak görünür. Dosyalarda uygulama bilgisi yoktur.
- "Sadece bu uygulama" yakalama filtresi uygulamanın o anki portlarından yazılır; uygulama sonradan yeni bağlantı açarsa o bağlantı yakalanmaz.
- Npcap için asgari sürüm 1.70.
- Kurulum sihirbazı ve güncelleyici henüz kod imzalı değil.
</details>

## Gizlilik ve güvenlik

- **Paket içerikleri hiçbir zaman** veritabanına veya loglara yazılmaz; yalnızca oturum boyunca bellekte tutulur. Tek istisna, senin başlattığın pcap/pcapng dışa aktarımı ve `.pwsession` kaydıdır; ikisinden önce de uyarı gösterilir.
- Yerel sunucu yalnızca `127.0.0.1`'e bağlanır, her açılışta rastgele bir erişim belirteci üretir ve DNS rebinding'e karşı Host/Origin denetimi yapar.
- Promiscuous mod kapalıdır: yalnızca bu bilgisayarın kendi trafiği görülür.
- Telemetri yoktur. Ağ bağlantısı yalnızca sürüm kontrolü ve güncelleme indirmek için GitHub'a yapılır, bu da ayarlardan kapatılabilir.
- Npcap asla sessizce kurulmaz veya pakete eklenmez.

Ayrıntılar: [PRIVACY.md](PRIVACY.md)

## Lisanslar

PackWhisper [MIT lisansı](LICENSE) ile yayımlanır.

Kullanılan kütüphaneler ve lisansları: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
Npcap, [Npcap lisansı](https://npcap.com/oem/redist.html) gereği uygulamayla birlikte dağıtılmaz; kullanıcı resmi siteden kendisi kurar.

<p align="center"><sub>PackWhisper · <a href="https://github.com/highlvmami">highlvmami</a></sub></p>
