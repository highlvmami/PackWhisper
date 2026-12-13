"""Builds the user guide site (P20) from the page definitions below into docs/site.

Plain static HTML, no framework. Run: python scripts/release/build_site.py
The Pages workflow (.github/workflows/pages.yml) runs it and publishes docs/site.
"""
from __future__ import annotations

import html
from pathlib import Path

SITE = Path(__file__).resolve().parents[2] / "docs" / "site"

PAGES = {
    "tr": {
        "title": "PackWhisper Kullanıcı Kılavuzu",
        "lang": "tr",
        "other": ("English", "en/"),
        "home": "Kılavuz",
        "download": "Kurulum sihirbazını indir",
        "intro": "PackWhisper, bilgisayarının ağ trafiğini yakalayıp anlaşılır hâle getiren bir görselleştirici ve laboratuvardır. Bu kılavuz kurulumdan ileri özelliklere kadar adım adım gider.",
        "sections": [
            ("kurulum", "Kurulum", [
                "Son sürümün kurulum sihirbazını GitHub sürümler sayfasından indir ve çalıştır. Sihirbaz yaklaşık 0,7 MB'tır, uygulamayı kurulum sırasında indirir.",
                "Canlı yakalama için Npcap gerekir. PackWhisper Npcap'i kendiliğinden kurmaz; sihirbaz sana resmi indirme sayfasını gösterir. Npcap olmadan dosya açma, demo kayıtları, laboratuvar, araçlar ve öğrenme bölümü çalışır.",
                "Bileşenler: çekirdek ve çalışma zamanı zorunludur. Dersler, demo kayıtları, GeoIP (dünya haritası için), komut satırı aracı ve örnek eklenti isteğe bağlıdır. Sonradan Setup.exe'yi yeniden çalıştırıp bileşen ekleyebilirsin.",
                "Güncellemeler uygulama içinden yapılır: Yardım menüsünden ya da Ayarlar'dan sürümü kontrol et. Bir güncelleme başarısız olursa eski sürüme geri döner.",
            ]),
            ("ilk-yakalama", "İlk yakalama", [
                "Üstteki listeden bir ağ arayüzü seç ve Başlat'a bas. Paketler listeye akar, bağlantılar sol panelde gruplanır.",
                "Yakalama filtresi kutusuna BPF yazarak sadece ilgilendiğin trafiği alabilirsin, örneğin port 443. Filtre kutusu yazdıkça ne anlama geldiğini gösterir.",
                "Promiscuous mod kapalıdır: yalnızca bu bilgisayarın kendi trafiği görülür. Bu bilerek böyledir.",
                "Durdur'a basınca yakalama biter. Ctrl+S ile pcap, pcapng ya da oturum dosyası olarak kaydedebilirsin.",
            ]),
            ("dosya-demo", "Dosya açma ve demo", [
                "Ctrl+O ile bir pcap ya da pcapng aç, ya da dosyayı pencereye sürükle. Dosyalar tamamen bu bilgisayarda işlenir.",
                "Npcap kurmadan denemek için Yardım menüsündeki Demo kayıtlarını aç. Bir web ziyareti, karışık protokoller, paket kayıplı bir indirme ve IPv6 el sıkışması hazırdır.",
                "Yardım menüsünden gezintiyi istediğin zaman yeniden başlatabilirsin.",
            ]),
            ("ekran", "Ekranı okumak", [
                "Sol panel bağlantıları listeler. Orta bölümde paket listesi ve görünümler vardır: oklar, katmanlar (soğan), grafikler, harita, ilişki grafiği ve analizler. Sağ panel seçili paketi sade bir dille açıklar.",
                "Paket listesinde bir satıra tıklayınca detay açılır. Bir alana tıklarsan hex görünümünde ilgili baytlar vurgulanır.",
                "Altı çizili terimlere tıklarsan sözlüğe gidersin.",
                "Ctrl+K komut paletini açar. Tüm komutlar menülerde de vardır.",
            ]),
            ("filtreler", "Süzgeçler", [
                "Paket listesinin üstündeki kutuya Wireshark tarzı ifadeler yazabilirsin: ip.addr == 192.168.1.5, tcp.port == 443, tcp.flags.syn == 1 && !tcp.flags.ack. Alan adlarını kutu önerir.",
                "Bir bağlantıyı seçmek listeyi o bağlantıyla sınırlar. Süzgeç ve bağlantı seçimi birlikte çalışır.",
                "Renklendirme kuralları, sütun düzenleyici ve yakalama uyarıları Düzen ve Görünüm menülerinden ayarlanır.",
            ]),
            ("analizler", "Analizler ve istatistikler", [
                "Analizler sekmesi uzman bilgisini (uyarılar ve hatalar), akışları, konuşma ve uç nokta tablolarını, protokol hiyerarşisini ve ağ sağlığı geçmişini toplar. Tablolar CSV ya da JSON olarak dışa aktarılır.",
                "Akışı takip et, bir TCP ya da UDP konuşmasının tamamını metin veya hex olarak gösterir.",
                "İki yakalamayı ya da iki paketi karşılaştırmak için Düzen menüsündeki Karşılaştır komutunu kullan. Paketleri işaretlemek için M, sıradakine gitmek için N, zaman referansı için T tuşu vardır.",
            ]),
            ("laboratuvar", "Laboratuvar, araçlar ve öğrenme", [
                "Laboratuvar, deterministik benzetimler çalıştırır: TCP, kayıp, yönlendirme, NAT, anahtarlama, DNS önbelleği, HTTP sürümleri. Aynı girdi her zaman aynı sonucu verir; senaryoyu paylaşabilirsin.",
                "Araçlar: ping, DNS sorgusu, yol izleme (haritada), alt ağ hesaplayıcı, yerel ağ keşfi (açık onayınla) ve üretici arama.",
                "Öğrenme bölümünde adım adım dersler, sınavlar ve sözlük vardır. Puan, rozet ya da sıralama yoktur.",
            ]),
            ("profiller", "Profiller ve eklentiler", [
                "Ayarlar'da profil oluşturabilir, değiştirebilir, dışa ve içe aktarabilirsin. Hazır profiller: Analiz, Sunum, Hafif. Düzen menüsündeki Ağ profilleri ev ağı ya da kafe Wi-Fi'si için süzgeç ve uyarı şablonları uygular.",
                "Eklentiler plugins klasöründeki DLL'lerdir. Ayarlar'da açıp kapatırsın, değişiklik yeniden başlatınca geçerli olur. Eklentiler tam yetkiyle çalışır, yalnızca güvendiklerini kullan. Geliştirici belgesi: docs/PLUGINS.md.",
            ]),
            ("komut-satiri", "Komut satırı", [
                "pwhisper aracı pencere açmadan çalışır: read, summary, stats, anonymize, capture, interfaces, subnet. pwhisper help hepsini listeler. Çıktı --json ya da --csv olabilir.",
                "Çıkış kodları: 0 başarılı, 1 kullanım hatası, 2 Npcap yok, 3 dosya sorunu, 4 diğer.",
            ]),
            ("gizlilik", "Gizlilik", [
                "Paket içerikleri diske, veritabanına ya da loga yazılmaz. Yerel sunucu yalnızca 127.0.0.1'de dinler. Telemetri yoktur. İnternete yalnızca sürüm kontrolü ve güncelleme indirmek için çıkılır, bu ayarlardan kapatılabilir.",
                "Paylaşmak istediğin bir yakalamayı önce anonimleştir: Dosya menüsündeki Kaydet penceresinde ya da pwhisper anonymize ile adresler tutarlı sahte değerlerle değişir, yükler sıfırlanır.",
            ]),
            ("sss", "Sık sorulanlar", [
                "Açılışta '.NET Desktop Runtime gerekli' hatası alıyorum: Setup.exe'yi yeniden çalıştır, eksik zorunlu bileşenleri onarır.",
                "Harita boş: Setup.exe'yi çalıştırıp GeoIP bileşenini işaretle.",
                "Canlı yakalama düğmesi kapalı: Npcap kurulu değil ya da sürümü eski. Uygulama bir uyarıyla bunu gösterir.",
                "HTTPS içeriğini göremiyorum: TLS şifrelidir, yalnızca el sıkışma bilgisi (sunucu adı, sürüm) görünür.",
                "Sorun bildirmek için GitHub'da issue aç; yakalama dosyası eklemeden önce anonimleştir.",
            ]),
        ],
    },
    "en": {
        "title": "PackWhisper User Guide",
        "lang": "en",
        "other": ("Türkçe", "../"),
        "home": "Guide",
        "download": "Download the setup wizard",
        "intro": "PackWhisper captures your computer's network traffic and makes it easy to understand. This guide goes from installation to the advanced features.",
        "sections": [
            ("install", "Installation", [
                "Download the setup wizard from the GitHub releases page and run it. The wizard is about 0.7 MB and downloads the app while it installs.",
                "Live capture needs Npcap. PackWhisper never installs Npcap by itself; the wizard points you to the official download page. Without Npcap you can still open files, use the demo captures, the lab, the tools and the learning section.",
                "Components: the core and the runtime are required. Lessons, demo captures, GeoIP (for the world map), the command line tool and the sample plugin are optional. Run Setup.exe again later to add components.",
                "Updates happen inside the app: check for a new version from the Help menu or Settings. A failed update rolls back to the previous version.",
            ]),
            ("first-capture", "Your first capture", [
                "Pick a network interface in the top bar and press Start. Packets stream into the list and connections are grouped in the left panel.",
                "Type a BPF expression in the capture filter box to keep only the traffic you care about, for example port 443. The box explains what your filter means as you type.",
                "Promiscuous mode is off: you only see this computer's own traffic. This is on purpose.",
                "Press Stop to end the capture. Ctrl+S saves it as pcap, pcapng or a session file.",
            ]),
            ("files-demo", "Opening files and the demo", [
                "Press Ctrl+O to open a pcap or pcapng file, or drag a file onto the window. Files are processed entirely on this computer.",
                "To try the app without Npcap, open the demo captures from the Help menu: a web visit, mixed protocols, a download with packet loss and an IPv6 handshake.",
                "You can start the guided tour again from the Help menu at any time.",
            ]),
            ("screen", "Reading the screen", [
                "The left panel lists connections. The middle holds the packet list and the views: arrows, layers (onion), charts, map, relationship graph and analyses. The right panel explains the selected packet in plain language.",
                "Click a row in the packet list to open its details. Click a field to highlight its bytes in the hex view.",
                "Click an underlined term to jump to the glossary.",
                "Ctrl+K opens the command palette. Every command is also in the menus.",
            ]),
            ("filters", "Filters", [
                "Type Wireshark-style expressions in the box above the packet list: ip.addr == 192.168.1.5, tcp.port == 443, tcp.flags.syn == 1 && !tcp.flags.ack. The box suggests field names.",
                "Selecting a connection limits the list to it. The filter and the connection selection work together.",
                "Colouring rules, the column editor and capture alerts are in the Edit and View menus.",
            ]),
            ("analyses", "Analyses and statistics", [
                "The Analyses tab collects expert information (warnings and errors), streams, conversation and endpoint tables, the protocol hierarchy and the network health history. Tables export as CSV or JSON.",
                "Follow stream shows a whole TCP or UDP conversation as text or hex.",
                "Use Compare in the Edit menu to compare two captures or two packets. M marks a packet, N jumps to the next mark, T sets the time reference.",
            ]),
            ("lab", "Lab, tools and learning", [
                "The lab runs deterministic simulations: TCP, loss, routing, NAT, switching, DNS caching, HTTP versions. The same input always gives the same result, so you can share a scenario.",
                "Tools: ping, DNS lookup, traceroute (drawn on the map), subnet calculator, local network discovery (only with your explicit consent) and vendor lookup.",
                "The learning section has step-by-step lessons, quizzes and a glossary. There are no points, badges or rankings.",
            ]),
            ("profiles", "Profiles and plugins", [
                "In Settings you can create, switch, export and import profiles. Built-in profiles: Analysis, Presentation, Light. Network profiles in the Edit menu apply filter and alert templates for a home network or a cafe Wi-Fi.",
                "Plugins are DLLs in the plugins folder. Turn them on or off in Settings; changes apply after a restart. Plugins run with full trust, so only use ones you trust. Developer guide: docs/PLUGINS.md.",
            ]),
            ("cli", "Command line", [
                "The pwhisper tool runs without a window: read, summary, stats, anonymize, capture, interfaces, subnet. pwhisper help lists them all. Output can be --json or --csv.",
                "Exit codes: 0 success, 1 usage error, 2 Npcap missing, 3 file problem, 4 other.",
            ]),
            ("privacy", "Privacy", [
                "Packet contents are never written to disk, the database or logs. The local server listens on 127.0.0.1 only. There is no telemetry. The internet is used only to check for and download updates, which you can turn off.",
                "Anonymise a capture before sharing it: use the Save window in the File menu or pwhisper anonymize. Addresses are replaced consistently and payloads are zeroed.",
            ]),
            ("faq", "Frequently asked questions", [
                "I get '.NET Desktop Runtime required' at start: run Setup.exe again, it repairs missing required components.",
                "The map is empty: run Setup.exe and tick the GeoIP component.",
                "The live capture button is disabled: Npcap is missing or too old. The app shows a notice about it.",
                "I cannot see HTTPS content: TLS is encrypted, only the handshake (server name, version) is visible.",
                "To report a problem, open an issue on GitHub and anonymise any capture first.",
            ]),
        ],
    },
}

CSS = """
:root { color-scheme: light dark; --bg:#fff; --fg:#1b2330; --muted:#5b6678; --line:#d9dfe8; --accent:#2563eb; }
@media (prefers-color-scheme: dark) { :root { --bg:#12161d; --fg:#e6e9ef; --muted:#9aa5b5; --line:#2b3340; --accent:#6aa5ff; } }
* { box-sizing: border-box; }
body { margin:0; background:var(--bg); color:var(--fg); font:16px/1.6 system-ui, "Segoe UI", sans-serif; }
.wrap { display:grid; grid-template-columns: 230px minmax(0, 760px); gap:40px; max-width:1100px; margin:0 auto; padding:24px; }
nav { position:sticky; top:24px; align-self:start; font-size:0.95rem; }
nav a { display:block; padding:4px 0; color:var(--muted); text-decoration:none; }
nav a:hover { color:var(--accent); }
h1 { font-size:1.9rem; margin:0 0 8px; }
h2 { margin-top:2.2rem; padding-top:0.5rem; border-top:1px solid var(--line); font-size:1.35rem; }
p { margin:0.7rem 0; }
.lead { color:var(--muted); }
.btn { display:inline-block; margin:8px 0 4px; padding:8px 16px; background:var(--accent); color:#fff; border-radius:6px; text-decoration:none; }
img { max-width:100%; border-radius:6px; border:1px solid var(--line); }
footer { margin:3rem 0 1rem; color:var(--muted); font-size:0.9rem; }
@media (max-width: 800px) { .wrap { grid-template-columns:1fr; } nav { position:static; } }
"""


def render(code: str, page: dict) -> str:
    prefix = "../" if code == "en" else ""
    nav = "".join(f'<a href="#{sid}">{html.escape(title)}</a>' for sid, title, _ in page["sections"])
    body = "".join(
        f'<h2 id="{sid}">{html.escape(title)}</h2>' + "".join(f"<p>{html.escape(p)}</p>" for p in paras)
        for sid, title, paras in page["sections"]
    )
    other_name, other_href = page["other"]
    return f"""<!doctype html>
<html lang="{page['lang']}">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>{html.escape(page['title'])}</title>
<link rel="stylesheet" href="{prefix}style.css" />
</head>
<body>
<div class="wrap">
<nav aria-label="{html.escape(page['home'])}"><strong>{html.escape(page['home'])}</strong>{nav}<a href="{other_href}">{html.escape(other_name)}</a></nav>
<main>
<h1>{html.escape(page['title'])}</h1>
<p class="lead">{html.escape(page['intro'])}</p>
<a class="btn" href="https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe">{html.escape(page['download'])}</a>
<p><img src="{prefix}images/packets.png" alt="PackWhisper" /></p>
{body}
<footer>PackWhisper · <a href="https://github.com/highlvmami/PackWhisper">GitHub</a></footer>
</main>
</div>
</body>
</html>
"""


def main() -> None:
    (SITE / "en").mkdir(parents=True, exist_ok=True)
    (SITE / "style.css").write_text(CSS.strip() + "\n", encoding="utf-8")
    (SITE / "index.html").write_text(render("tr", PAGES["tr"]), encoding="utf-8")
    (SITE / "en" / "index.html").write_text(render("en", PAGES["en"]), encoding="utf-8")
    print("site built")


if __name__ == "__main__":
    main()
