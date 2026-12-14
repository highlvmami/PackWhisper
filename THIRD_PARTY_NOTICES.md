# Üçüncü taraf bileşenler

İngilizce sürümü: [THIRD_PARTY_NOTICES.en.md](THIRD_PARTY_NOTICES.en.md).

Her bağımlılık bir ihtiyaç için eklendi. Yeni bağımlılık eklerken bu tabloya nedenini ve lisansını yaz.

## .NET (NuGet)

| Paket | Sürüm | Lisans | Neden |
|---|---|---|---|
| [SharpPcap](https://github.com/dotpcap/sharppcap) | 6.3.1 | MIT | Npcap/libpcap üzerinden canlı yakalama (A1) |
| [PacketDotNet](https://github.com/dotpcap/packetnet) | 1.4.8 | MPL-2.0 | SharpPcap'in bağımlılığı (bağlantı katmanı türleri). Kendi çözücülerimiz alan bayt ofsetlerini (C2/C9) verebilmek için doğrudan bayt düzeyinde yazıldı. |
| [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) | 1.0.4370.26 | Microsoft WebView2 SDK lisansı (BSD-3 benzeri) | Arayüzü uygulama penceresinde göstermek |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) | 8.0.34 | MIT | Yerel ayarlar veritabanı (O4) |
| SQLitePCLRaw (bundle_e_sqlite3, Microsoft.Data.Sqlite bağımlılığı) | 2.1.x | Apache-2.0 | SQLite yerel kitaplığı |
| [SQLite](https://sqlite.org) | — | Public domain | Veritabanı motoru |
| [Serilog.AspNetCore](https://github.com/serilog/serilog-aspnetcore) | 8.0.3 | Apache-2.0 | Yapılandırılmış loglama |
| [Serilog.Sinks.File](https://github.com/serilog/serilog-sinks-file) | 8.0.0 | Apache-2.0 | Dönen log dosyaları |
| ASP.NET Core / .NET | 8.0 | MIT | Uygulama içi sunucu, SignalR, WPF |
| [System.Text.Json](https://github.com/dotnet/runtime) | 8.0.5 | MIT | Kurulum sihirbazında (.NET Framework 4.8) manifest okuma |
| [System.Net.Http.Json](https://github.com/dotnet/runtime) | 8.0.1 | MIT | Kurulum sihirbazında JSON indirme |
| [Costura.Fody](https://github.com/Fody/Costura) / [Fody](https://github.com/Fody/Fody) | 6.0.0 / 6.9.2 | MIT | Kurulum sihirbazının kütüphanelerini tek exe'ye gömer (yalnızca derlemede) |
| [PolySharp](https://github.com/Sergio0694/PolySharp) | 1.15.0 | MIT | Yeni C# özelliklerini .NET Framework 4.8'de derlemek için (yalnızca derlemede, kaynak üretir) |

Yalnızca testlerde: xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), xunit.runner.visualstudio (Apache-2.0).

## Arayüz (npm)

| Paket | Lisans | Neden |
|---|---|---|
| [@microsoft/signalr](https://www.npmjs.com/package/@microsoft/signalr) | MIT | Canlı olay akışı istemcisi |
| d3-scale, d3-axis, d3-selection, d3-shape, d3-force, d3-geo, d3-zoom, d3-array, d3-drag, d3-transition | ISC | Grafikler, harita ve bağlantı ağı grafiği |
| [topojson-client](https://www.npmjs.com/package/topojson-client) | ISC | Harita verisini açma |
| [world-atlas](https://www.npmjs.com/package/world-atlas) (Natural Earth) | ISC, veri public domain | Dünya haritası çizimi |
| [gifenc](https://www.npmjs.com/package/gifenc) | MIT | Animasyonlu GIF dışa aktarma |
| Vite, TypeScript, Vitest, jsdom (yalnızca geliştirme) | MIT | Derleme ve test |

## IP konum verisi

Ülke bilgisi için [DB-IP Lite Country](https://db-ip.com/db/download/ip-to-country-lite) verisi
(CC BY 4.0, atıf: "IP Geolocation by DB-IP") kullanılır. Veri sürüm sırasında `scripts/geoip/build_geoip.py`
ile `content/geoip` altına derlenir. Arama tamamen bilgisayarında yapılır, hiçbir adres dışarı gönderilmez;
özel ve yerel adresler hiç konumlandırılmaz.

## Üretici (OUI) verisi

Yerel ağ keşfinde cihaz üreticisini göstermek için IEEE OUI kayıt defteri,
[oui-data](https://github.com/silverwind/oui-data) paketinden (BSD-2-Clause) alınır ve sürüm sırasında
`scripts/oui/build_oui.py` ile `content/oui` altına derlenir. Arama bilgisayarında yapılır.

İzleyici listesi (`content/trackers/trackers.json`) PackWhisper için yazılmış küçük bir listedir; bilinen reklam, analiz ve telemetri alan adlarını içerir ve üçüncü taraf bir liste kopyalamaz. Daha büyük bir açık liste kullanmak isteyen kendi dosyasını veri klasörüne koyabilir; o listenin lisansı ve atfı o dosyayı koyan kişiye aittir.

Sonraki aşamalarda eklenecekler (henüz eklenmedi): QuestPDF (lisans koşulları
eklenirken değerlendirilecek).

## Npcap
[Npcap](https://npcap.com) ücretsiz lisansı uygulamayla birlikte yeniden dağıtıma ve sessiz kuruluma
izin vermez. PackWhisper Npcap'i içermez; kullanıcıyı resmi indirme sayfasına yönlendirir.
