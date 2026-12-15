# Privacy

The Turkish version of this page is [PRIVACY.md](PRIVACY.md); both say the same thing.

PackWhisper is a learning tool and does not share your traffic with anyone. This page explains in plain words what data it keeps, why, and when it is deleted.

## Packets
- Captured or opened packets are kept **in memory only**, for that session. They are deleted when you close the app or start a new capture.
- Packet contents (payloads) are **never** written to the database or to log files.
- When you open a pcap file, it is read as a stream into the app's server; no copy is written to disk.
- For teaching purposes the screen can show DNS query names, the TLS SNI and unencrypted HTTP headers and bodies. "Follow stream" shows the content of a connection on screen only; nothing is written anywhere unless you press "Save as text" yourself.
- The summary kept for comparing captures contains only totals by application, country, protocol and domain name; it has no packets or content.
- Memory is limited (a ring buffer, 500 MB by default): when the limit is reached, the oldest packets are dropped from memory.
- **The only exception is your explicit request:** if you export packets as `.pcap` or `.pcapng`, or save the session as `.pwsession`, the file contains the full content of your traffic, your bookmarks and your notes. The app warns you every time before saving and recommends anonymising before you share. You decide where the file is saved.
- A `.pwsession` file is read in memory when opened; its contents are not extracted to disk.

## Application mapping
During live capture, Windows' connection table (the IP Helper API) is read to find out which application a connection belongs to. The application name and icon are shown on screen only and are not stored anywhere.

## Only your own traffic
The network adapter is not opened in promiscuous mode: only traffic coming to and leaving this computer is visible, and other devices' traffic is not listened to. The app has no packet injection or forged packet sending.

## What is stored on your computer
Location: `%LocalAppData%\PackWhisper` (the `data` folder inside the app folder in the portable version).

| File | Contents | When it is deleted |
|---|---|---|
| `packwhisper.db` | Settings (language, theme, last interface used, last capture filter, memory limit, columns, colouring rules, panel layout, and the names and paths of recently opened files, and so on). The recent files list can be cleared from the start screen. Bookmarks and notes are not here; they live in the `.pwsession` file you save. | When you uninstall and choose to delete your settings as well |
| `logs\packwhisper-*.log` | App events and errors; no packet contents, domain names or addresses | Files older than 14 days are removed automatically |
| `device-inventory.json` | Devices found by local network scans (MAC address, vendor, last address, the name and note you typed). It grows only when you run a scan | With Tools > Local network > "Forget all known devices", or when you uninstall |
| `privacy-history.json` | Per-application tracker and plaintext warning counts at the end of each live capture session (no content, no host names, at most 200 records) | With the clear button on the Analyses > Privacy page, or when you uninstall |
| `crash-reports\` | Created only when you choose "Save error report" | Until you delete it |
| `WebView2\` | The browser cache of the interface window | When you uninstall |

## Internet connections
- **There is no telemetry.** The app does not send usage data.
- The only automatic request is the update check to GitHub (it can be turned off in the settings).
- The speed test runs only when you tick the box and press the button, and it exchanges only test data with speed.cloudflare.com. The Wi-Fi scan reads the operating system's own scan and sends nothing anywhere.
- Ping, traceroute, the DNS resolver and local network discovery on the Tools tab send packets only when you press the button; nothing runs in the background.
- The DNS resolver queries names from your own computer starting at the root servers; if a referral points to a private or local address, it does not go there.
- Local network discovery needs you to tick the consent box; it scans only the private subnet your computer is on (at most a /22, or a /24 if larger) and applies a rate limit. The MAC vendor lookup uses a file on your computer.

## Local server
The interface is served by a small server that runs only on `127.0.0.1`. It cannot be reached from outside; a new random access key is generated every time the app starts, and requests that do not know the key are rejected.
