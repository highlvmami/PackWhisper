# Simülasyonlar

Laboratuvar sayfasındaki her şey bir simülasyondur: parametrelerden hesaplanır, gerçek bir ağın ölçümü değildir. Arayüz bunu her yerde "Simülasyon" etiketiyle gösterir.

Ortak ilkeler:

- Motorlar `PackWhisper.Simulation` içindedir ve arayüzden bağımsızdır. Sunucu yalnızca `/api/sim/*` uçlarıyla onları çağırır.
- Zaman sanaldır; gerçek saate bakılmaz. Rastgelelik için kendi SplitMix64 üretecimiz kullanılır. Aynı parametre ve aynı tohum her zaman aynı sonucu verir; senaryo dosyasını paylaşmak bu yüzden işe yarar.
- Bir paketin kaybolup kaybolmayacağı `hash(tohum, akış, sıra numarası, deneme)` ile belirlenir. Böylece Tahoe, Reno ve CUBIC (ya da Go-Back-N ve Selective Repeat) aynı kayıp düzeniyle karşılaşır ve fark yalnızca algoritmadan gelir.
- Çıktılar sınırlıdır: en çok 20.000 olay ve 4.000 grafik noktası.

## TCP tıkanıklık denetimi (D1, D2)

Model:

- Tek bir darboğaz hattı: bant genişliği ve tail-drop kuyruğu (paket sayısıyla). Kuyruk doluyken gelen paket atılır; bu gerçek tıkanıklıktır.
- Yol gecikmesi her yönde RTT/2. Veri segmentleri ayrıca `rastgele kayıp` oranıyla kaybolabilir.
- ACK'ler kaybolmaz. Alıcı her segment için birikimli ACK yollar; sırasız gelen segment yinelenen ACK doğurur.
- Zaman aşımı (RTO) `max(200 ms, 3 × RTT)` ya da elle verilen değerdir; ardışık zaman aşımlarında ikiye katlanır.
- Yavaş başlangıç: her ACK cwnd'yi bir segment artırır. `ssthresh` değerine ulaşınca tıkanıklıktan kaçınma: RTT başına bir segment.
- Üç yinelenen ACK: hızlı yeniden gönderim. Tahoe cwnd'yi 1'e düşürür ve yavaş başlangıca döner. Reno `ssthresh = cwnd/2`, `cwnd = ssthresh + 3` yapar, hızlı kurtarmaya girer ve yeni ACK'te `ssthresh`'e iner.
- CUBIC sadeleştirilmiştir: kayıpta β = 0,7 ile küçülür, ardından kübik eğriyle (C = 0,4) büyür. Gerçek çekirdek uygulamalarının ayrıntıları (HyStart, TCP dostu bölge) yoktur.
- Zaman aşımında bütün algoritmalar cwnd'yi 1'e düşürür ve gönderilmemiş sayılan yerden devam eder.

Basitleştirmeler: SACK, gecikmeli ACK, alıcı penceresi, bağlantı kurulumu ve kapanışı, birden çok akış yoktur.

## Go-Back-N, Selective Repeat ve dur-bekle (D3, D4)

Model (Kurose ve Ross, bölüm 3.4):

- Gönderici paketleri `paket aralığı` kadar arayla hatta verir; kanal RTT/2 gecikir. Veri paketi ve ACK birbirinden bağımsız olarak kaybolabilir.
- Go-Back-N: tek zamanlayıcı, birikimli ACK. Zaman aşımında pencerenin başından itibaren hepsi yeniden gönderilir. Alıcı sırasız paketi atar ve son sıralı paket için ACK yollar.
- Selective Repeat: paket başına zamanlayıcı, paket başına ACK. Alıcı sırasız paketi saklar, boşluk dolunca sırayla teslim eder. Yalnızca zamanlayıcısı dolan paket yeniden gönderilir.
- Dur-bekle (rdt 3.0): pencere 1; paketlerde değişen bit (0/1) gösterilir.
- Zaman aşımı sıfır verilirse 1,5 × RTT kullanılır. RTT'den küçük bir değer gereksiz yeniden gönderimleri gösterir; bunlar istatistik tablosunda ayrıca sayılır.

Basitleştirme: dizi numaraları sarmaz (mod yok). Selective Repeat'te pencerenin dizi uzayının yarısını geçmemesi gerektiği konusu ayrı bir ders konusudur ve burada modellenmez.

## Hazır ayarlar ve senaryo dosyası (D5, D6)

Hazır ayarlar: kayıpsız hat, yüksek gecikme, tıkanık darboğaz. Senaryo dosyası (`.pwscenario`) şu biçimde bir JSON'dur:

```json
{ "format": "pwscenario", "version": 1, "kind": "race", "name": "...", "algorithm": "reno", "tcp": { ... }, "arq": { ... } }
```

`kind` değeri `reno`, `race`, `window` ya da `saw` olabilir. Dosya en çok 64 KB olabilir. Açarken sunucu biçimi, sürümü ve türü denetler, sayıları sınırlara çeker; hatalı dosya `lab.errors.*` anahtarlı bir hata verir. Dosyada yakalama verisi yoktur, yalnızca deney ve sayılar vardır.

## Adım adım mod (D7)

Olaylar (`sim.tcp.*`, `sim.arq.*` anahtarları) çevrilmiş açıklama cümleleriyle listelenir. "Yalnızca önemli olaylar" açıkken kayıplar, zaman aşımları, faz değişimleri ve hızlı yeniden gönderimler gösterilir; sıradan gönderim ve ACK'ler atlanır. İki protokol yan yana çalışırken olaylar zamana göre birleştirilir ve hangi protokole ait olduğu etiketlenir.
