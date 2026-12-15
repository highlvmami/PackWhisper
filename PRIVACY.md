# Gizlilik

PackWhisper bir öğrenme aracıdır ve senin trafiğini kimseyle paylaşmaz. Bu sayfa hangi veriyi
neden tuttuğunu ve ne zaman sildiğini sade bir dille anlatır.

## Paketler
- Yakalanan veya açılan paketler **yalnızca bellekte**, o oturum boyunca tutulur. Uygulamayı kapattığında ya da yeni bir yakalama başlattığında silinir.
- Paket içerikleri (payload) **asla** veritabanına veya log dosyalarına yazılmaz.
- Bir pcap dosyası açtığında dosya uygulamanın sunucusuna akış halinde okunur; bir kopyası diske yazılmaz.
- Ekranda eğitim amacıyla gösterilenler: DNS sorgu adları, TLS SNI, şifresiz HTTP başlıkları/gövdesi. "Akışı takip et" bir bağlantının içeriğini yalnızca ekranda gösterir; "Metin olarak kaydet" düğmesine kendin basmadıkça hiçbir yere yazılmaz.
- Yakalamaları karşılaştırmak için tutulan özet yalnızca uygulama, ülke, protokol ve alan adı toplamlarını içerir; paket ya da içerik yoktur.
- Bellek sınırlıdır (halka tampon, varsayılan 500 MB): sınıra ulaşınca en eski paketler bellekten atılır.
- **Tek istisna senin açık isteğindir:** Paketleri `.pcap`/`.pcapng` olarak dışa aktarırsan ya da oturumu `.pwsession` olarak kaydedersen dosya trafiğinin tam içeriğini, yer işaretlerini ve notlarını içerir. Uygulama kaydetmeden önce her seferinde uyarır ve paylaşmadan önce anonimleştirmeyi önerir. Dosyayı nereye kaydedeceğine sen karar verirsin.
- `.pwsession` dosyası açılırken içi diske çıkarılmaz, bellekte okunur.

## Uygulama eşleme
Canlı yakalamada bir bağlantının hangi uygulamaya ait olduğunu bulmak için Windows'un bağlantı tablosu
(IP Helper API) okunur: uygulamanın adı ve simgesi yalnızca ekranda gösterilir, hiçbir yere kaydedilmez.

## Yalnızca kendi trafiğin
Ağ kartı promiscuous modda açılmaz: yalnızca bu bilgisayara gelen ve buradan çıkan trafik görülür,
başka cihazların trafiği dinlenmez. Uygulamada paket enjeksiyonu veya sahte paket gönderme yoktur.

## Bilgisayarında saklananlar
Konum: `%LocalAppData%\PackWhisper` (taşınabilir sürümde uygulama klasöründeki `data`).

| Dosya | İçerik | Ne zaman silinir |
|---|---|---|
| `packwhisper.db` | Ayarlar (dil, tema, son seçilen arayüz, son yakalama filtresi, bellek sınırı, sütunlar, renk kuralları, panel düzeni ve son açılan dosyaların adı ile yolu …). Son açılanlar listesi başlangıç ekranından temizlenebilir. Yer işaretleri ve notlar burada değil, senin kaydettiğin `.pwsession` dosyasında durur. | Uygulamayı kaldırırken "ayarlarımı da sil" seçilirse |
| `logs\packwhisper-*.log` | Uygulama olayları ve hatalar; paket içeriği, alan adı veya adres içermez | 14 günden eskiler otomatik |
| `device-inventory.json` | Yerel ağ taramasında bulunan cihazlar (MAC adresi, üretici, son adres, senin yazdığın ad ve not). Yalnızca sen tarama yapınca büyür | Araçlar > Yerel ağ > "Bilinen tüm cihazları unut" ile, ya da uygulamayı kaldırırken |
| `privacy-history.json` | Her canlı yakalama oturumunun sonunda uygulama başına izleyici ve düz metin uyarı sayıları (içerik ve alan adı yok, en çok 200 kayıt) | Analizler > Gizlilik sayfasındaki temizle düğmesiyle, ya da uygulamayı kaldırırken |
| `crash-reports\` | Yalnızca sen "Hata raporunu kaydet" dersen oluşur | Sen silene kadar |
| `WebView2\` | Arayüz penceresinin tarayıcı önbelleği | Uygulamayı kaldırırken |

## İnternet bağlantıları
- **Telemetri yok.** Uygulama kullanım verisi göndermez.
- Tek otomatik istek, güncelleme kontrolü için GitHub'a yapılır (Aşama 2; ayarlardan kapatılabilir).
- Hız testi yalnızca sen kutuyu işaretleyip düğmeye basınca çalışır ve speed.cloudflare.com ile yalnızca test verisi alışverişi yapar. Wi-Fi taraması işletim sisteminin kendi taramasını okur ve hiçbir yere veri göndermez.
- Araçlar sekmesindeki ping, traceroute, DNS çözümleyici ve yerel ağ keşfi yalnızca sen düğmeye bastığında paket gönderir; arka planda hiçbir şey çalışmaz.
- DNS çözümleyici kök sunuculardan başlayarak adı kendi bilgisayarından sorgular; bir yönlendirme özel veya yerel bir adrese işaret ediyorsa o adrese gitmez.
- Yerel ağ keşfi için izin kutusunu işaretlemen gerekir; yalnızca bilgisayarının bulunduğu özel alt ağı tarar (en çok /22, daha büyükse /24) ve hız sınırı uygular. MAC üretici eşlemesi bilgisayarındaki dosyadan yapılır.

## Yerel sunucu
Arayüz, yalnızca `127.0.0.1` adresinde çalışan küçük bir sunucudan gelir. Dışarıdan erişilemez;
her açılışta yeni bir rastgele erişim anahtarı üretilir ve bu anahtarı bilmeyen istekler reddedilir.

English version: [PRIVACY.en.md](PRIVACY.en.md).
