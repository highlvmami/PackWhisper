# Simülasyonlar

Simülasyon motorları Aşama 8–9'da eklenecek (D1–D7, K1–K6). Temel ilkeler:

- Tüm simülasyonlar `PackWhisper.Simulation` içinde, arayüzden bağımsızdır.
- Sanal zaman (`SimulationClock`) ve seed'li rastgele sayı üreteci kullanılır; aynı parametre + seed her zaman aynı sonucu verir (D6 senaryo paylaşımı ve birim testleri için).
- Her simülasyon için bu belgeye modelin kuralları ve yaptığı basitleştirmeler yazılacak.
