# Komut satırı

`pwhisper` aracı pencere açmadan kayıt dosyalarını okur, bölüp birleştirir ve istatistik çıkarır. Komutların tam listesi için `pwhisper help` yaz.

## Sekme tamamlama
Komut, seçenek ve `stats` türleri sekme tuşuyla tamamlanır. Betiği bir kez kabuk ayar dosyana ekle.

PowerShell (`$PROFILE` dosyasına):

```powershell
pwhisper completion powershell | Out-String | Invoke-Expression
```

Bash (`~/.bashrc`):

```bash
source <(pwhisper completion bash)
```

Zsh (`~/.zshrc`):

```bash
source <(pwhisper completion zsh)
```

## PowerShell modülü
Komut satırı bileşeni kurulduysa uygulama klasöründe `PowerShell\PackWhisper` modülü bulunur. Çıktıyı metin yerine nesne olarak verir.

```powershell
Import-Module "$env:LOCALAPPDATA\Programs\PackWhisper\PowerShell\PackWhisper"
Get-PwSummary .\kayit.pcapng
Get-PwPacket .\kayit.pcapng -Filter "dns" | Select-Object -First 10
Get-PwStatistic conversations .\kayit.pcapng | Sort-Object bytes -Descending
Merge-PwCapture birlesik.pcapng a.pcapng, b.pcapng
```

Komutlar: `Get-PwSummary`, `Get-PwPacket`, `Get-PwStatistic`, `Get-PwInterface`, `Get-PwSubnet`, `Merge-PwCapture`, `Convert-PwCapture`, `Export-PwAnonymizedCapture`. Modül `pwhisper.exe` dosyasını PATH içinde ya da kurulum klasöründe arar.
