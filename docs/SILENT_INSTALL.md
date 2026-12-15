# Sessiz kurulum

Kurulum sihirbazı pencere açmadan da çalışır. Bu, betikler, kurumsal dağıtım ve winget için gerekir. Sihirbaz bu modda hiçbir soru sormaz; sonuç çıkış kodu ve günlük dosyasıyla bildirilir.

```powershell
PackWhisper-Setup.exe /S --accept-license
```

Lisans (MIT) sihirbazda onay kutusuyla kabul edilir; sessiz kurulumda bu onay `--accept-license` ile verilmelidir. Mevcut bir kurulum güncellenirken gerekmez.

## Seçenekler

| Seçenek | Anlamı |
| --- | --- |
| `/S`, `/SILENT`, `/VERYSILENT`, `--silent`, `--quiet` | Pencere açmadan çalışır. |
| `--accept-license` | Lisansı kabul eder (yeni kurulumda zorunlu). |
| `--dir <klasör>` veya `/DIR=<klasör>` | Kurulum klasörü. Varsayılan: kullanıcının `AppData\Local\Programs\PackWhisper` klasörü. |
| `--all-users` | Tüm kullanıcılar için kurar. Yönetici olarak çalıştırmak gerekir. |
| `--components a,b` | Yalnızca verilen bileşenler (zorunlu olanlar her zaman eklenir). Verilmezse önerilen küme kurulur. |
| `--full` | Tüm bileşenleri kurar. |
| `--no-desktop-shortcut`, `--no-start-menu`, `--no-associations` | Masaüstü kısayolunu, Başlat menüsü kısayolunu veya dosya ilişkilendirmelerini atlar. |
| `--add-to-path` | `pwhisper` komut satırı aracını PATH'e ekler. |
| `--launch` | Kurulumdan sonra uygulamayı açar. |
| `--lang tr` veya `--lang en` | Günlük dili. |
| `--offline <klasör>` | İnternetsiz kurulum için tam paketin klasörü. |
| `--uninstall` | Kaldırır. `--delete-data` kullanıcı verilerini de siler. |

## Çıkış kodları

| Kod | Anlamı |
| --- | --- |
| 0 | Başarılı |
| 1 | Kurulum başarısız (ayrıntı günlükte) |
| 2 | Sürüm bilgisi alınamadı (internet yok) |
| 3 | Lisans kabul edilmedi |
| 4 | Bilinmeyen seçenek |
| 5 | Yönetici yetkisi gerekiyor |
| 6 | Kaldırılacak bir kurulum yok |

## Npcap

Sessiz kurulum Npcap'i kurmaz ve indirmez. Canlı yakalama için Npcap ayrıca kurulmalıdır; dosya açma, analiz ve laboratuvar onsuz çalışır. Sihirbazın normal modunda Npcap adımı bu yüzden ayrı ve açık bir onayla yapılır.

## Not

Bu mod bir Windows makinesinde gerçek kurulumla denenmedi; seçeneklerin okunması birim testlerle, derlemesi CI ile doğrulanır. Sorun görürseniz günlük dosyasını (`%TEMP%` altındaki PackWhisper günlüğü) bir iletiyle paylaşın.
