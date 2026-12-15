# Çeviri

Arayüz Türkçe, İngilizce, Almanca ve İspanyolca olarak kullanılabilir. Almanca ve İspanyolca ilk sürümde yapay zeka destekli otomatik çeviridir ve insan gözüyle gözden geçirilmemiştir; yanlış ya da kulağa garip gelen cümleler olabilir. Düzeltmek isteyenlere çok teşekkür ederiz.

## Nasıl katkı verilir
1. Metinler `content/i18n/de.json` ve `content/i18n/es.json` dosyalarındadır. Anahtarlar `content/i18n/en.json` ile aynıdır.
2. Bir cümleyi düzeltmek için ilgili değeri değiştir. `{ad}` gibi süslü parantezli yer tutucuları olduğu gibi bırak.
3. Bir anahtar dosyada yoksa uygulama İngilizce metni gösterir. Eksik cümleyi eklemek yeterlidir.
4. `npm test` (frontend klasöründe) her dilin yer tutucularını ve anahtarlarını denetler.
5. Değişikliği çekme isteği olarak gönder; kısa bir açıklama yeterlidir.

Yeni bir dil eklemek için `en.json` dosyasını kopyalayıp çevir, `AppSettings.SupportedLanguages` listesine, `frontend/src/i18n.ts` dosyasındaki `LANGUAGES` ve `LOCALES` tablolarına ve ayarlar penceresindeki dil listesine ekle.

## Kapsam
Çevrilenler: menüler, düğmeler, hata iletileri, analiz ve laboratuvar metinleri, araçlar, rapor. Henüz çevrilmeyenler (Almanca ve İspanyolca seçiliyken İngilizce görünür): "Bu ne demek?" açıklamaları, dersler, sınav soruları, sözlük ve kurulum sihirbazı.
