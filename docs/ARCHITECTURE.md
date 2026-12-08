# Mimari

## Katmanlar

```
PackWhisper.Plugin.Abstractions   ← bağımlılıksız sözleşme (eklentiler yalnızca bunu referans alır)
        ↑
PackWhisper.Core                  ← modeller, çözücü zinciri, oturum, ayar/i18n sözleşmeleri (saf C#)
        ↑                ↑
PackWhisper.Capture   PackWhisper.Dissectors (yalnızca Abstractions'a bağlı)
        ↑                ↑
PackWhisper.Server  (ASP.NET Core, SignalR, SQLite, Serilog)
        ↑
PackWhisper.Desktop (WPF + WebView2)      PackWhisper.Cli
```

## Veri akışı
1. **`IPacketSource`** ham paketleri (`RawPacket`: zaman, bağlantı katmanı türü, baytlar) üretir.
   - `LivePacketSource` — SharpPcap, promiscuous kapalı, sürücü iş parçacığından `Channel` ile ayrılır; kuyruk dolarsa paket atılır ve sayılır.
   - `FilePacketSource` — saf C# pcap/pcapng okuyucu; herhangi bir `Stream` üzerinde çalışır (dosya veya HTTP istek gövdesi), ilerleme bildirir.
   - `MemoryPacketSource` — testler ve ileride demo modu.
2. **`DissectionPipeline`** bağlantı türüne göre ilk protokolü seçer (Ethernet, loopback, raw IP) ve her çözücünün bildirdiği `NextProtocol` ile zinciri yürütür. Hiçbir çözücünün tanımadığı baytlar `Data` katmanı olur. Bir eklenti hata fırlatırsa paket yine gösterilir (`malformed` katmanı) ve hata loglanır.
3. Çözücüler `PacketFacts` içine tipli bilgileri (adresler, portlar, TCP bayrakları …) yazar; böylece üst katmanlar metin ayrıştırmaz.
4. **`CaptureSession`** paketi numaralandırır, `PacketStore`'a (yalnızca bellek) ekler ve `PacketDecoded` olayını yayar.
5. **`SessionManager` → `PacketBroadcaster`** paketleri 50 ms'lik gruplar halinde SignalR ile arayüze iter; durum (sayaçlar, ilerleme, bellek) saniyede iki kez gider.
6. **`NetEventEngine`** (Core/Tracking) her paketi yayından önce işler: TCP durum makineleri (B1), sorun tespiti (B9), RTT (B10), DNS sorgu/cevap eşleme ve IP → ad haritası (B2), ICMP/ARP istek-cevap eşleme. TCP yükleri sıraya konup `IStreamAnalyzer` eklentilerine verilir (TLS hello'ları, HTTP). Sonuç `NetEvent` akışıdır (`TcpEvent`, `RttSampleEvent`, `MessageEvent`, `UdpDatagramEvent`); `EventStore`'da yalnızca bellekte tutulur. Analizörler, görev ve rozet motorları ileride bu akışı dinler.
7. Takip, paketin `Analysis` alanına göreli seq/ack ve not anahtarlarını (`tcp.retransmission` …) yazar; arayüz bunları çevirerek gösterir.

## Yerel sunucu güvenliği
- Kestrel yalnızca `IPAddress.Loopback` üzerinde, rastgele boş portta dinler.
- `AccessTokenMiddleware`: Host başlığı yalnızca `127.0.0.1:<port>`/`localhost:<port>` olabilir (DNS rebinding), yabancı Origin reddedilir, istek ya `pw_session` çerezini (başlatma URL'si `/?pw_token=…` ile verilir, HttpOnly + SameSite=Strict) ya da `X-PackWhisper-Token` başlığını taşımalıdır.
- WebView2 yalnızca sunucunun kendi adresine gidebilir; diğer bağlantılar varsayılan tarayıcıda açılır.

## Ayarlar
`AppSettings` bir profilin tüm ayarlarıdır; SQLite'ta profil başına tek JSON satırı olarak tutulur
(`settings_profiles`). Yeni ayar eklemek şema değişikliği gerektirmez; eksik alanlar varsayılana düşer.
Şema sürümü `PRAGMA user_version` ile izlenir.

## i18n
Tek kaynak `content/i18n/<dil>.json`. Arayüz bu dosyaları derleme sırasında paketler, masaüstü kabuğu
çalışma anında okur. Sunucu hata mesajı göndermez, **hata kodu** (i18n anahtarı) gönderir.

## Network tools (Stage 11)

`PackWhisper.Tools/Net` holds the logic and `Api/ToolsEndpoints.cs` the `/api/tools/*` routes. Everything that touches the network goes through an interface so tests never do: `IPinger` (ICMP), `IDnsTransport` (UDP and TCP DNS) and `IArpProber` (Windows `SendARP`; elsewhere ping plus `/proc/net/arp`). `ToolsService` holds the real implementations and lets tests replace them.

- Ping and traceroute: `PingTools`; count is capped at 50, interval at 200 ms minimum, size at 1400 bytes; traceroute stops after six silent hops.
- DNS: `DnsWire` encodes and decodes messages (with name compression); `DnsResolver` goes from the root hints down, at most 12 queries, and only follows referral addresses that are public, so a hostile zone cannot make the tool probe the local network.
- LAN discovery: `LanDiscovery.ScanAsync` refuses without consent, refuses any subnet that is not one of the machine's own private ones, cuts anything larger than /22 down to /24, and limits parallel probes. Vendor names come from `content/oui/oui.tsv` (built by `scripts/oui/build_oui.py`, shipped in the geoip component).
- Subnet and IP info are pure functions (`SubnetCalculator`, `IpInfo`); the country uses the offline GeoIP file.
- The frontend is `views/toolsView.ts`; the tools mode replaces the workspace like the laboratory does.

## Learning (Stage 12)

`PackWhisper.Learning` loads lessons, the quiz bank and the glossary from `content/lessons`, `content/quizzes` and `content/glossary` (JSON, each text as `{tr, en}`). `Api/LearnEndpoints.cs` serves them under `/api/learn/*`.

- A lesson step with `watch` lists `NetEventKind` names. `StepChecker` finishes it when the open session holds such an event newer than the point where the step began (`/api/learn/position` gives that point); with `any` it searches the whole capture, which is how lessons work with pcap files and demo captures.
- `QuizBuilder.Generate` makes questions from the open capture using the templates in `content/quizzes/generated.json`; `Build` mixes them into the bank deterministically for a seed.
- The frontend wraps the first mention of each glossary alias in an `<abbr class="term">` (`glossary.ts`); `views/learnView.ts` is the Learn mode.
- Nothing is stored: no scores, badges or progress files.
