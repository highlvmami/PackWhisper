# winget paketi

`manifests/winget/<sürüm>/` altında üç dosya var: sürüm, yükleyici ve yerel ayar manifestleri. Yeni bir sürümden sonra:

```powershell
python scripts/release/make_winget.py 0.14.0 PackWhisper-Setup.exe
winget validate --manifest manifests/winget/0.14.0
```

Sonra [winget-pkgs](https://github.com/microsoft/winget-pkgs) deposuna `manifests/h/highlvmami/PackWhisper/<sürüm>/` altında pull request açılır (`wingetcreate submit` ile de olur). Bu adım hesabına bağlı olduğu için elle yapılır.

Kurulum sihirbazı `/S --accept-license` ile sessiz çalışır (ayrıntılar: [SILENT_INSTALL.md](SILENT_INSTALL.md)); manifest bu anahtarları `InstallerSwitches` altında verir. Manifestteki SHA-256 yer tutucudur, `make_winget.py` gerçek dosyadan hesaplar. Sessiz kurulum Windows üzerinde gerçek bir makinede denenmedi; göndermeden önce `winget install --manifest manifests/winget/<sürüm>` ile yerelde denemek gerekir.
