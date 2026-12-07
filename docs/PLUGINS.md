# Eklenti yazma

> Aşama 1: sözleşme ve yükleyici hazır. Adım adım örnek eklenti ve ayarlardaki eklenti yönetim
> ekranı Aşama 14'te tamamlanacak.

## Sözleşme
Eklentiler yalnızca `PackWhisper.Plugin.Abstractions.dll`'e referans verir.

```csharp
public sealed class MyProtocolDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("example.myproto", "MyProto", "1.0.0", Protocols: [ProtocolIds.UdpPayload], Priority: 0);

    // UDP/TCP yükleri "udp.payload" / "tcp.payload" olarak duyurulur; port ve içerikle karar ver.
    public bool CanDissect(DissectionContext context) =>
        context.Length >= 4 && (context.Facts.SourcePort == 7777 || context.Facts.DestinationPort == 7777);

    public DissectionResult Dissect(DissectionContext context)
    {
        var data = context.Data;                       // yalnızca bu dilimi oku
        var fields = new List<ProtocolField>
        {
            new("myproto.version", data[0].ToString(), context.Offset, 1),
        };
        var layer = new ProtocolLayer("myproto", "MyProto", context.Offset, 4, context.Length, "MyProto v" + data[0], fields);
        return DissectionResult.Final(layer);
    }
}
```

Kurallar:
- Çözücüler **durumsuz ve iş parçacığı güvenli** olmalı.
- `ProtocolField.Offset` çerçeve içindeki **mutlak** bayt konumudur (hex vurgulama için).
- Kesilmiş (snaplen) veriye dayanıklı ol; hata fırlatmak yerine `DissectionResult.Final` döndür.
- Ortak bilgileri `context.Facts`'e yaz; kendi bilgilerin için `Facts.Extra["eklentiId.ad"]`.
- Bir "olay" üretmek için `IProtocolMessage` uygulayan bir kayıt yaz ve `context.Facts.Messages.Add(...)` ile ekle;
  Core bunu `MessageEvent` olarak akışa koyar (DNS, ARP, ICMP, DHCP çözücüleri böyle çalışır).

### Birden fazla segmente yayılan protokoller
Tek pakette bitmeyen protokoller (TLS el sıkışması, HTTP) için `IStreamAnalyzer` yaz. Core her TCP
bağlantısının iki yönünü sıraya koyar, istemcinin ilk baytlarıyla `Accepts` çağırır ve kabul eden ilk
çözümleyicinin `CreateParser()` ile oluşturduğu ayrıştırıcıya baytları sırayla verir. Ayrıştırıcı
bağlantıya özeldir (durum tutabilir); işi bitince `Done = true` döndürür ve Core tamponlamayı bırakır.
Örnekler: `TlsStreamAnalyzer`, `HttpStreamAnalyzer`.

## Yükleme
DLL'i uygulama klasöründeki `plugins/` içine koy. Uygulama başlarken yüklenir; hatalı eklenti
uygulamayı durdurmaz, loglanır ve atlanır. Ayarlardaki `DisabledPlugins` listesi eklentiyi kapatır.
