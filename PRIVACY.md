# Gizlilik

PackWhisper bir öğrenme aracıdır ve senin trafiğini kimseyle paylaşmaz. Bu sayfa hangi veriyi
neden tuttuğunu ve ne zaman sildiğini sade bir dille anlatır.

## Paketler
- Yakalanan veya açılan paketler **yalnızca bellekte**, o oturum boyunca tutulur. Uygulamayı kapattığında ya da yeni bir yakalama başlattığında silinir.
- Paket içerikleri (payload) **asla** veritabanına veya log dosyalarına yazılmaz.
- Bir pcap dosyası açtığında dosya uygulamanın sunucusuna akış halinde okunur; bir kopyası diske yazılmaz.
- Ekranda eğitim amacıyla gösterilenler: DNS sorgu adları, TLS SNI, şifresiz HTTP başlıkları/gövdesi (sonraki aşamalarda).
- **Tek istisna senin açık isteğindir:** Bir oturumu `.pcap` olarak dışa aktarırsan (Aşama 5) dosya trafiğinin tam içeriğini içerir. Uygulama bunu dışa aktarmadan önce uyarır ve paylaşmadan önce anonimleştirmeyi önerir.

## Yalnızca kendi trafiğin
Ağ kartı promiscuous modda açılmaz: yalnızca bu bilgisayara gelen ve buradan çıkan trafik görülür,
başka cihazların trafiği dinlenmez. Uygulamada paket enjeksiyonu veya sahte paket gönderme yoktur.

## Bilgisayarında saklananlar
Konum: `%LocalAppData%\PackWhisper` (taşınabilir sürümde uygulama klasöründeki `data`).

| Dosya | İçerik | Ne zaman silinir |
|---|---|---|
| `packwhisper.db` | Ayarlar (dil, tema, son seçilen arayüz …). Sonraki aşamalarda yer işaretleri, notlar, rozetler, ders ilerlemesi. | Uygulamayı kaldırırken "ayarlarımı da sil" seçilirse |
| `logs\packwhisper-*.log` | Uygulama olayları ve hatalar; paket içeriği, alan adı veya adres içermez | 14 günden eskiler otomatik |
| `crash-reports\` | Yalnızca sen "Hata raporunu kaydet" dersen oluşur | Sen silene kadar |
| `WebView2\` | Arayüz penceresinin tarayıcı önbelleği | Uygulamayı kaldırırken |

## İnternet bağlantıları
- **Telemetri yok.** Uygulama kullanım verisi göndermez.
- Tek otomatik istek, güncelleme kontrolü için GitHub'a yapılır (Aşama 2; ayarlardan kapatılabilir).
- Ping, traceroute ve DNS araçları yalnızca sen çalıştırdığında istek gönderir (Aşama 10).

## Yerel sunucu
Arayüz, yalnızca `127.0.0.1` adresinde çalışan küçük bir sunucudan gelir. Dışarıdan erişilemez;
her açılışta yeni bir rastgele erişim anahtarı üretilir ve bu anahtarı bilmeyen istekler reddedilir.
