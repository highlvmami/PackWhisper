# Yol haritası ve sınırlamalar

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
| 16 | Protokoller, analizler, kullanım | 40 yeni protokol, "ne oldu" özeti, zaman çizelgesi, gecikme, TCP/TLS/DNS raporları, IO grafiği, yakalama sihirbazı, kayıtlı süzgeçler, dosya sekmeleri, yeni laboratuvarlar, sessiz kurulum | Tamam (HTTP/3, FTP çıkarma, MLD, Wi-Fi izleme kipi yok) |
| 17 | Araçlar ve ulaşılabilirlik | Hız ve bufferbloat testi, Wi-Fi analizi, ağ envanteri, izleyici geçmişi ve düz metin uyarıları, örnek eklentiler, komut satırı tamamlama ve PowerShell modülü, renk körlüğü paleti, karşılaştırma raporu, Almanca ve İspanyolca (otomatik çeviri) | Tamam (Wi-Fi ve hız testi gerçek ağda denenmedi) |
| 18 | İzleme ve özetler | Uygulamayı izle ve süreç ağacı, canlı "şu an ne oluyor" şeridi, klasördeki yakalamaların özet tablosu, sözlük teriminden pakete geçiş, görsel alt ağ çizimi | Tamam (süreç ağacı gerçek Windows'ta denenmedi) |

<details>
<summary><b>P grubu: profesyonel cila</b></summary>

| ID | Özellik |
|---|---|
| P4 | winget manifesti ve sessiz kurulum (`/S --accept-license`) hazır; gönderim elle yapılır (docs/WINGET.md) (tamam) |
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

Her sürümün değişiklikleri: [changelog](changelog).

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

