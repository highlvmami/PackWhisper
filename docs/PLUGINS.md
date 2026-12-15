# Eklenti yazma

İngilizce sürüm: [PLUGINS.en.md](PLUGINS.en.md).

## Hızlı başlangıç
`samples/plugins/` altında iki çalışan örnek var:

- `ExampleDissector`: UDP 7777 portunda uydurma bir protokolü çözen şablon. Kendi protokolün için klasörü kopyala, adı ve alanları değiştir.
- `ExampleResetCounter`: TCP sıfırlamalarını sayan basit bir çözümleyici (analyzer).

Adımlar:
1. `samples/plugins/ExampleDissector` klasörünü kopyala ve yeniden adlandır.
2. `MyProtocolDissector.cs` içinde `Descriptor`, `CanDissect` ve `Dissect` metotlarını kendi protokolüne göre yaz.
3. `dotnet build -c Release` ile derle.
4. Çıkan DLL'i `PackWhisper.exe`'nin yanındaki `plugins` klasörüne koy ve uygulamayı yeniden başlat.
5. Ayarlar > Eklentiler sayfasında eklentiyi görür, istersen kapatırsın.

Çözücünü denemek için `tests/PackWhisper.Core.Tests/SamplePluginTests.cs` dosyasındaki gibi bir test yaz: `PacketBuilder` ile sahte bir paket üret ve `DissectionPipeline.Decode` çıktısına bak.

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
