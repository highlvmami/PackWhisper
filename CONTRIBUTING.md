# Katkıda bulunma / Contributing

PackWhisper'a katkı vermek istediğin için teşekkürler. Bu belge Türkçe başlar, İngilizce özeti en altta.

## Başlamadan önce

- Hata bildirmek ya da özellik önermek için bir issue aç. Şablonlar sorulacakları listeler.
- Büyük bir değişikliğe başlamadan önce issue üzerinde kısaca konuşalım, emeğin boşa gitmesin.
- Güvenlik açığını issue olarak açma, [SECURITY.md](SECURITY.md) dosyasındaki yolu izle.

## Geliştirme ortamı

Gerekenler: .NET 8 SDK, Node.js 20 veya üstü, canlı yakalama denemek için Npcap. Kurulum ve test komutları [README](README.md) içinde.

```powershell
cd frontend; npm ci; npm test; npm run build; cd ..
dotnet test
```

Pull request açmadan önce iki test takımı da geçmeli. CI aynı komutları Windows üzerinde çalıştırır.

## Kurallar

- Kod, yorum ve commit mesajları İngilizce; arayüz metinleri `content/i18n/tr.json` ve `en.json` dosyalarında, ikisi de güncel tutulur.
- Paket içeriği hiçbir yere kaydedilmez. Veritabanına, loga ya da dosyaya paket yükü yazan değişiklik kabul edilmez.
- Yerel sunucu yalnızca `127.0.0.1` üzerinde dinler. Bunu gevşeten değişiklik kabul edilmez.
- Saldırı amaçlı özellik (tarama, sahte paket, ele geçirme) eklenmez. Proje öğrenme ve inceleme içindir.
- Oyunlaştırma (rozet, puan, görev) ve sınıf/öğretmen özellikleri projenin kapsamında değildir.
- `PackWhisper.Deployment` ve `PackWhisper.Installer` .NET Framework 4.8 ile de derlenir; yalnızca .NET 8'de olan API'leri oraya koyma.
- Yeni bir özellik için test ekle. Test dosyaları gerçek trafik değil, `tests/fixtures` içindeki belgeleme adresleriyle üretilmiş örnekleri kullanır.
- Belgelerde süslü dil, emoji ve gereksiz madde işareti kullanma; düz cümleler yeterli.

## Pull request

1. Depoyu çatalla, `main` üzerinden bir dal aç.
2. Küçük, tek amaçlı commitler yap. Mesajın ilk satırı değişikliği anlatsın.
3. Testleri çalıştır, arayüz değiştiyse ekran görüntüsü ekle.
4. Şablondaki kutuları doldur.

Katkın projenin lisansı altında yayımlanır (lisans belirlendiğinde LICENSE dosyasında yazacak).

## In English

Open an issue first for anything big. Keep code, comments and commit messages in English and keep both `tr.json` and `en.json` in sync. Never write packet payloads anywhere, keep the server on `127.0.0.1`, add no offensive features, and add tests. Run `dotnet test` and `npm test` before opening a pull request. Report security problems privately as described in [SECURITY.md](SECURITY.md).
