<p align="center">
  <img src="docs/images/banner.png" alt="PackWhisper" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe"><b>Kurulum sihirbazını indir (Windows, yaklaşık 0,7 MB)</b></a>
  &nbsp;·&nbsp;
  <a href="https://highlvmami.github.io/PackWhisper/">Kılavuz</a>
  &nbsp;·&nbsp;
  <a href="README.en.md">English</a>
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest"><img alt="Son sürüm" src="https://img.shields.io/github/v/release/highlvmami/PackWhisper?label=s%C3%BCr%C3%BCm&color=3b82f6" /></a>
  <a href="https://github.com/highlvmami/PackWhisper/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/highlvmami/PackWhisper/actions/workflows/ci.yml/badge.svg" /></a>
  <a href="LICENSE"><img alt="Lisans: MIT" src="https://img.shields.io/badge/lisans-MIT-22c55e" /></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0ea5e9" />
</p>

PackWhisper, bilgisayarının ağ trafiğini yakalayıp ders kitabındaki çizimler gibi anlaşılır hâle getirir. Bir siteye girdiğinde TCP el sıkışmasını oklarla, bir paketin katmanlarını iç içe kutularla görürsün; her alanın ne işe yaradığı sade bir dille yazılıdır. Paket içeriği hiçbir yere kaydedilmez, telemetri yoktur, her şey bilgisayarında kalır.

## Neler yapar

Canlı yakalama için Npcap, ya da hazır `.pcap` ve `.pcapng` dosyaları kullanılır; Npcap olmadan dosya açma, demo kayıtları, laboratuvar ve araçlar çalışır. Her bağlantı oklarla çizilir, her paket katmanlarına ve baytlarına ayrılır, yanındaki panel seçtiğin şeyi açıklar. Hız, gecikme, protokol dağılımı ve konuşulan ülkeler grafik ve haritayla gösterilir.

Yaklaşık 70 protokol çözülür: DNS, TLS, HTTP/2, QUIC, SIP, SSH el sıkışması, MQTT, WireGuard, BGP ve daha fazlası. Analizler sayfası bir yakalamayı "ne oldu" özetiyle sade cümlelere döker; ayrıca zaman çizelgesi, uygulama başına gecikme, TCP tanısı, TLS ve DNS raporları, IO grafiği, Wireshark tarzı süzgeçler, akışı takip etme, uzman bilgisi, iki yakalamayı karşılaştırma, uyarı kuralları ve ağ sağlığı geçmişi sunar. Gizlilik sayfası şifresiz alışverişleri açıklar ve uygulamaların izleyici alan adlarına ne kadar bağlandığını zaman içinde gösterir. İstersen bir SSLKEYLOGFILE ile TLS içeriğini çözebilir, HTTP yanıtlarındaki dosyaları çıkarabilir ve RTP çağrılarını inceleyebilirsin. Yakalama sihirbazı, kayıtlı süzgeçler ve süzgeç oluşturucu yeni başlayanlara yardım eder.

Laboratuvarda TCP, paket kaybı, yönlendirme, NAT, anahtarlama, DNS önbelleği, HTTP sürümleri, TLS el sıkışması ve sahte yanıtlara karşı savunmalar benzetimlerle adım adım izlenir (saldırı yoktur, hiçbir sahte paket gönderilmez). Araçlar bölümünde ping, DNS sorgusu, yol izleme, alt ağ hesaplayıcı, hız ve bufferbloat testi, Wi-Fi kanal analizi ve (yalnızca onayınla) adlandırılabilen, yeni cihazları belirten yerel ağ envanteri bulunur. Öğrenme bölümünde dersler, sınavlar ve sözlük yer alır; puan ya da rozet yoktur.

Paylaşmak için yakalamayı anonimleştirip dışa aktarabilir, rapor üretebilirsin. `pwhisper` komut satırı aracı aynı işleri pencere açmadan yapar; PowerShell, Bash ve Zsh için sekme tamamlama ve bir PowerShell modülü vardır. Arayüz Türkçe ve İngilizcedir; Almanca ve İspanyolca ilk sürümde otomatik çeviridir. Eklentiler (`samples/plugins` altında şablon var), profiller, renk körlüğüne uygun palet ve yüksek karşıtlık teması desteklenir.

## Ekran görüntüleri

<table>
  <tr>
    <td width="50%"><img src="docs/images/arrows.png" alt="Ok diyagramı" /><p align="center">Ok diyagramı: el sıkışmadan kapanışa bir HTTP bağlantısı</p></td>
    <td width="50%"><img src="docs/images/onion.png" alt="Paket katmanları ve hex" /><p align="center">Paket katmanları ve hex görünümü</p></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/packets.png" alt="Paket listesi" /><p align="center">Paket listesi, süzgeç ve zaman çizelgesi</p></td>
    <td width="50%"><img src="docs/images/light.png" alt="Açık tema" /><p align="center">Açık tema</p></td>
  </tr>
</table>

## Kurulum

1. [PackWhisper-Setup.exe](https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe) dosyasını indirip çalıştır. Sihirbaz seçtiğin bileşenleri GitHub'dan indirir, doğrular ve kurar.
2. Canlı yakalama için [Npcap](https://npcap.com/#download) gerekir (en az 1.70). Lisansı birlikte dağıtıma izin vermediği için sihirbaz seni resmi sayfaya yönlendirir, sen kurarsın.
3. Uygulama her açılışta yeni sürüm arar ve tek tıkla günceller. Sihirbazı yeniden çalıştırınca onarım, bileşen ekleme ve kaldırma seçenekleri çıkar.

Sessiz kurulum için [docs/SILENT_INSTALL.md](docs/SILENT_INSTALL.md) dosyasına bak. Kurulumsuz kullanım için sürüm sayfasında taşınabilir bir zip, internetsiz bilgisayarlar için tam paket vardır. Gereksinim Windows 10 veya 11 (x64); arayüz Microsoft Edge WebView2 ile açılır, yoksa varsayılan tarayıcıda açılır. Sürümler henüz kod imzalı olmadığı için SmartScreen uyarı verirse "Ek bilgi" ve "Yine de çalıştır" seçilir.

## Kaynaktan derleme

.NET 8 SDK ve Node.js 20 veya üstü gerekir.

```powershell
git clone https://github.com/highlvmami/PackWhisper
cd PackWhisper
cd frontend; npm ci; npm run build; cd ..
dotnet run --project src/PackWhisper.Desktop
```

Testler için `dotnet test` ve `cd frontend; npm test` komutları kullanılır. Komut satırı aracı: `dotnet run --project src/PackWhisper.Cli -- help`.

Mimari, eklenti geliştirme, sürüm çıkarma ve performans notları [docs](docs) klasöründedir: [ARCHITECTURE](docs/ARCHITECTURE.md), [PLUGINS](docs/PLUGINS.md), [CLI](docs/CLI.md), [RELEASE](docs/RELEASE.md), [PERFORMANCE](docs/PERFORMANCE.md), [SIMULATIONS](docs/SIMULATIONS.md). Aşama listesi ve bilinen sınırlamalar [docs/ROADMAP.md](docs/ROADMAP.md) dosyasındadır. Katkı vermek için [CONTRIBUTING.md](CONTRIBUTING.md), güvenlik bildirimi için [SECURITY.md](SECURITY.md) dosyalarına bak.

## Katkıda bulunmak

PackWhisper'ı birlikte geliştirmeyi çok isterim. Hata bildirmek, bir protokol çözümleyicisi eklemek, çeviriyi düzeltmek ([docs/TRANSLATING.md](docs/TRANSLATING.md)) ya da anlatımı sadeleştirmek için yardım etmen yeterli. Küçük bir düzeltme de, yeni bir özellik de değerli. Bir fikrin varsa önce bir issue açıp konuşabiliriz. Nasıl başlayacağın [CONTRIBUTING.md](CONTRIBUTING.md) dosyasında, güvenlik açıkları için [SECURITY.md](SECURITY.md) kullanılır.

## Gizlilik ve güvenlik

Paket içerikleri veritabanına ya da loglara yazılmaz, yalnızca oturum boyunca bellekte tutulur; tek istisna senin kaydettiğin dosyalardır. Yerel sunucu yalnızca `127.0.0.1` üzerinde dinler, her açılışta rastgele bir belirteç kullanır ve Host ile Origin denetimi yapar. Promiscuous mod kapalıdır, yalnızca bu bilgisayarın kendi trafiği görülür. Telemetri yoktur; ağ yalnızca sürüm kontrolü ve güncelleme indirmek için kullanılır ve bu ayarlardan kapatılabilir. Ayrıntılar [PRIVACY.md](PRIVACY.md) dosyasındadır.

## Kod imzalama politikası

Kurulum dosyaları, SignPath Foundation tarafından sağlanan ücretsiz sertifika ve SignPath.io hizmetiyle imzalanır (başvuru sürecinde; onaylanana kadar sürümler imzasızdır ve Windows "bilinmeyen yayımcı" uyarısı gösterebilir). Yalnızca bu depodaki kaynak koddan GitHub Actions ile derlenen dosyalar imzalanır. İmza onayını yalnızca depo sahibi verir. Uygulama kullanıcı verisi toplamaz, bkz. [PRIVACY.md](PRIVACY.md).

## Lisans

PackWhisper [MIT lisansı](LICENSE) ile yayımlanır. Kullanılan kütüphaneler [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) dosyasında listelidir. Npcap uygulamayla birlikte dağıtılmaz.
