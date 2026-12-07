# Sürüm yayınlama

Aşama 2'de GitHub Actions ile derleme, test, yayınlama ve `manifest.json` üretimi; kurulum sihirbazı,
portable ZIP ve kod imzalama adımları bu belgeye eklenecek.

Şu an CI (`.github/workflows/ci.yml`) her push ve PR'da Windows üzerinde arayüzü derler, Vitest ve
`dotnet test` çalıştırır.
