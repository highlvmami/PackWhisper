# Güvenlik politikası

## Desteklenen sürümler

Yalnızca en son yayımlanan sürüm güvenlik düzeltmesi alır.

## Açık bildirme

Bir güvenlik açığı bulduysan lütfen herkese açık issue açma. Bunun yerine bu depodaki **Security** sekmesinden "Report a vulnerability" ile özel bir bildirim gönder. Bildirimde şunları yaz: hangi sürüm, nasıl yeniden üretilir, etkisi ne.

Beklentiler: bildirimini birkaç gün içinde gördüğümüzü yazarız, düzeltme hazır olunca sürümü ve teşekkürü duyururuz. Bu bir kişisel projedir, bu yüzden kesin bir süre garantisi veremiyoruz.

## Kapsam

Özellikle şunlar ilgilendirir:

- Yerel sunucunun `127.0.0.1` dışına açılması, erişim belirtecinin atlanması, Host/Origin denetiminin aşılması.
- Paket içeriğinin diske, veritabanına ya da loga yazılması.
- Bozuk bir pcap/pcapng dosyasıyla çökme, bellek tükenmesi veya kod çalıştırma.
- Güncelleme paketinin doğrulanmadan uygulanması.
- Eklenti yüklemede beklenmeyen kod çalışması. Eklentiler kullanıcının kendi koyduğu DLL'lerdir ve tam yetkiyle çalışır; yalnızca güvendiğin eklentileri kullan.

Kapsam dışı: Npcap'in kendi açıkları (onları Npcap projesine bildir) ve kullanıcının kendi bilgisayarında zaten sahip olduğu yetkiyle yapılabilenler.

English version: [SECURITY.en.md](SECURITY.en.md).
