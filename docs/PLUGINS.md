# Eklenti yazma

> Aşama 1: sözleşme ve yükleyici hazır. Adım adım örnek eklenti ve ayarlardaki eklenti yönetim
> ekranı Aşama 14'te tamamlanacak.

## Sözleşme
Eklentiler yalnızca `PackWhisper.Plugin.Abstractions.dll`'e referans verir.

```csharp
public sealed class MyProtocolDissector : IProtocolDissector
{
    public DissectorDescriptor Descriptor { get; } =
        new("example.myproto", "MyProto", "1.0.0", Protocols: ["udp-payload"], Priority: 0);

    public bool CanDissect(DissectionContext context) => context.Length >= 4;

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

## Yükleme
DLL'i uygulama klasöründeki `plugins/` içine koy. Uygulama başlarken yüklenir; hatalı eklenti
uygulamayı durdurmaz, loglanır ve atlanır. Ayarlardaki `DisabledPlugins` listesi eklentiyi kapatır.
