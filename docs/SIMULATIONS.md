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

## Yönlendirme (K1)

Ağı kendin çizersin: router ekle, sürükle, iki routera sırayla tıklayıp bağlantı çiz, bir bağlantıya tıklayıp maliyetini (1–15) değiştir. En çok 12 router. Boş ya da hatalı ağ varsayılan örneğe döner.

- Link state: Dijkstra, seçilen kaynak router için. Her adımda en yakın kesinleşmemiş router seçilir (eşitlikte ada göre), komşuları gevşetilir. Bir bağlantı koparsa herkes bilgiyi alır ve Dijkstra baştan çalışır; sonsuza sayma yoktur.
- Distance vector: senkron Bellman-Ford turları. Her router `D(x,y) = min c(x,v) + D(v,y)` değerini komşuların önceki turdaki vektörlerinden hesaplar. Ağ oturunca seçilen bağlantı kopar ve turlar sürer: yedek yolu olmayan hedef için maliyetler 3, 5, 7 ... diye tırmanır (sonsuza sayma). 16 "ulaşılamaz" sayılır (RIP gibi), bu sınır olmasaydı sayım sürerdi.
- Poisoned reverse: bir router, bir hedefe giden yolu komşusu üzerinden kullanıyorsa o komşuya hedefin maliyetini sonsuz bildirir. Sonsuza sayma çok daha kısa sürer; üçgen gibi üç ya da daha fazla routerlık döngüleri çözmez, ders kitabındaki sınırlama aynen geçerlidir.
- Basitleştirme: zamanlayıcı, güncelleme aralığı ve mesaj kaybı yok; mesaj sayısı her turda her router için komşu sayısıdır.

## NAT (K2)

Bir NAT yönlendiricisi, tek genel adres ve bir tablo. Giden pakette (iç IP, port) → (genel IP, yeni port) kaydı açılır; kayıt (iç adres, iç port, karşı sunucu) üçlüsüyle aranır. Gelen paket yalnızca dış portu ve karşı sunucu tabloyla eşleşirse içeri çevrilir; yoksa atılır. Kayıtlar `boşta kalma süresi` kadar paket görmezse silinir, süre her pakette yenilenir.

Senaryo tohumdan üretilir: her bağlantı bir iç cihazdan uydurma bir sunucuya gider, kısa süre sonra cevap gelir, bir süre sonra aynı bağlantıda yeniden konuşulur (bazen kayıt arada silinmiştir ve yeni port alınır). Sonunda süresi dolmuş bir kayda gelen geç bir cevap ve dışarıdan yabancı bir deneme atılır.

Basitleştirme: portlar sırayla verilir, TCP/UDP ayrımı, ICMP ve parçalama yok.

## Switch MAC öğrenme (K3)

Her portta bir cihaz. Her çerçevede önce kaynak MAC arrival portuyla tabloya yazılır ya da yenilenir, sonra hedefe bakılır: yayın ya da bilinmeyen hedef → geldiği port dışındaki her porta yayılır (flooding); bilinen hedef başka portta → yalnızca oraya; aynı portta → atılır. Kayıtlar `kayıt ömrü` kadar o kaynaktan çerçeve görmezse silinir. İsteğe bağlı olarak ortada bir cihaz başka bir porta takılır; tablo eski portu söylemeye devam eder (çerçeve yanlış porta gider) ta ki yeni porttan bir çerçeve gelene kadar.

Basitleştirme: her portta tek cihaz, STP ve VLAN yok.

## ALOHA ve CSMA/CD (K4)

Üç protokol aynı trafiği görür: boşta her istasyon her tikte `Yük / (istasyon × çerçeve uzunluğu)` olasılıkla yeni bir çerçeve alır, yani yük "çerçeve süresi başına yeni çerçeve"dir. Zaman tik birimiyle ilerler (çerçeve varsayılan 10 tik).

- Pure ALOHA: çerçeve hemen gönderilir, zaman olarak çakışan çerçevelerin hepsi bozulur, gönderen rastgele (1 ile 8 çerçeve süresi) bekleyip yeniden dener.
- Slotted ALOHA: yalnızca dilim başlarında (dilim = çerçeve süresi) gönderilir, aynı dilimde iki gönderen çarpışır.
- CSMA/CD (1-persistent): hattı dinler, boşsa gönderir. Aynı 2 tiklik çekişme diliminde başlayanlar çarpışır, 2 tik karışma işareti yayılır, her biri `0 .. 2^n−1` dilim (n çarpışma sayısı, en çok 10) bekler; 16 çarpışmadan sonra çerçeve bırakılır.
- Verim S, zamanın başarılı çerçevelerle dolu payıdır. Yük taraması 0,1–3 aralığında dokuz noktada üç protokolü çalıştırır.

Ders kitabındaki `S = G e^(−2G)` ve `S = G e^(−G)` eğrilerinde G yeniden gönderimleri de sayar; burada yalnızca yeni çerçeveler sayıldığından ve sınırlı sayıda istasyon olduğundan ALOHA verimi yük arttıkça eğrilerden daha çok düşer (yeniden denemeler yükü büyütür). CSMA/CD'de yayılma gecikmesi bir tiktir.

## DNS önbelleği (K5)

Çözümleyici cevapları TTL kadar önbellekte tutar. Miss'te kökten aşağı iner ama hangi sunucunun bir TLD'yi (`com`) ve bir alan adını (`example.com`) yönettiğini de `sunucu bilgisi ömrü` kadar hatırlar: alan adı biliniyorsa 1 sorgu (yetkili), TLD biliniyorsa 2 (TLD, yetkili), hiçbiri yoksa 3 (kök, TLD, yetkili). Süre = istemci–çözümleyici RTT + sorgu sayısı × sunucu RTT; hit yalnızca istemci RTT'dir. Sorgu listesi `saniye ad [ttl]` satırlarıdır (en çok 40, geçersiz adlar atılır). Basitleştirme: tek tür kayıt, olumsuz önbellek, CNAME ve sunucu hatası yok.

## HTTP/1.1, HTTP/2, HTTP/3 yarışı (K6)

1 ms adımlı akışkan model: bağlantının bant genişliği, o anda veri akıtan dosyalar arasında eşit paylaşılır. Cevap, istekten bir RTT sonra gelmeye başlar. Sayfa önce HTML'dir; diğer dosyalar HTML tamamlanınca istenir.

- HTTP/1.1: en çok N bağlantı (varsayılan 6), her birinde aynı anda tek istek (pipelining yok): dosyalar sırada bekler. Kayıp yalnızca o bağlantıyı bekletir.
- HTTP/2: tek TCP bağlantısı, bütün dosyalar çoğullanır. Bir paket kaybolursa TCP sırayı bozmadığı için bağlantıdaki bütün dosyalar bir RTT bekler (head-of-line blocking).
- HTTP/3: tek QUIC bağlantısı, kayıp yalnızca paketi kaybolan akışı bekletir.
- Kurulum: HTTP/1.1 ve 2 için TCP 1 RTT + TLS (1.3: 1 RTT, 1.2: 2 RTT); HTTP/3 için 1 RTT, 0-RTT açıkken 0.
- Kayıp: paket (1460 bayt) numarasına göre `(tohum, dosya, paket, deneme)` ile belirlenir; üç protokol aynı paketleri kaybeder, yeniden gönderilen paketin ayrı bir şansı vardır.
- Basitleştirme: yavaş başlangıç ve tıkanıklık penceresi yok, sunucu işlem süresi yok, her kayıp tam bir RTT bekletir.
