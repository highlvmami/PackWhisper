<p align="center">
  <img src="docs/images/banner.png" alt="PackWhisper" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe"><b>Download the setup wizard (Windows, about 0.7 MB)</b></a>
  &nbsp;·&nbsp;
  <a href="https://highlvmami.github.io/PackWhisper/en/">Guide</a>
  &nbsp;·&nbsp;
  <a href="README.md">Türkçe</a>
</p>

PackWhisper captures your computer's real network traffic and explains it the way a networking textbook would. When you visit a site you see the TCP handshake drawn as arrows, a packet's layers as nested boxes, and every field explained in plain language. Packet contents are never saved, there is no telemetry, and everything stays on your computer.

## What it does

Capture live traffic with Npcap or open `.pcap` and `.pcapng` files; without Npcap, files, the demo captures, the lab and the tools still work. Every connection is drawn as an arrow diagram, every packet is split into its layers and bytes, and a side panel explains whatever you select. Throughput, latency, protocol shares and the countries you talk to are shown as charts and a map.

For analysis there are Wireshark-style filters, follow stream, expert information, conversation tables, capture comparison, alerts and a network health history. With an SSLKEYLOGFILE you can decrypt TLS, you can extract files from HTTP responses, and you can inspect RTP calls.

The lab simulates TCP, packet loss, routing, NAT, switching, DNS caching and HTTP versions step by step. The tools include ping, DNS lookup, traceroute, a subnet calculator and local network discovery (only with your consent). The learning section has lessons, quizzes and a glossary, with no points or badges.

To share a capture you can anonymise it and export it, or create a report. The `pwhisper` command line tool does the same jobs without a window. The interface is available in Turkish and English, with first machine-translated German and Spanish versions, and plugins and profiles are supported.

## Install

Download and run the [setup wizard](https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe). It is small because it downloads the app during setup. Live capture needs [Npcap](https://npcap.com/#download) 1.70 or newer; PackWhisper never installs it silently or bundles it, and everything else works without it. Windows 10 or 11 (x64) is required. Releases are not code signed yet, so SmartScreen may ask you to choose "More info" and "Run anyway".

## Build from source

You need the .NET 8 SDK, Node.js 20 or newer, and Npcap for live capture.

```powershell
git clone https://github.com/highlvmami/PackWhisper
cd PackWhisper
cd frontend; npm ci; npm run build; cd ..
dotnet run --project src/PackWhisper.Desktop
```

Tests:

```powershell
dotnet test
cd frontend; npm test
```

Command line examples:

```powershell
dotnet run --project src/PackWhisper.Cli -- summary tests/fixtures/tcp-http-ipv4.pcap --json
dotnet run --project src/PackWhisper.Cli -- stats conversations tests/fixtures/tcp-http-ipv4.pcap --csv
```

## Privacy and security

- Packet contents are never written to the database or to logs. They stay in memory for the session. The only exceptions are the pcap or session files you choose to save, and you are warned before that.
- The local server listens on `127.0.0.1` only, uses a random token on every start and checks Host and Origin against DNS rebinding.
- Promiscuous mode is off, so only this computer's own traffic is visible.
- There is no telemetry. The network is used only to check for and download updates, which you can turn off.

See [PRIVACY.en.md](PRIVACY.en.md) and [SECURITY.en.md](SECURITY.en.md).

## Contributing

I would be glad to build PackWhisper together with others. Reporting a bug, adding a protocol dissector, fixing a translation ([docs/TRANSLATING.en.md](docs/TRANSLATING.en.md)) or making an explanation simpler all help, and a small fix is as welcome as a new feature. If you have an idea, open an issue first and we can talk it through. Start with [CONTRIBUTING.en.md](CONTRIBUTING.en.md); security problems go through [SECURITY.en.md](SECURITY.en.md). Architecture notes are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), the plugin guide in [docs/PLUGINS.md](docs/PLUGINS.md) and the release process in [docs/RELEASE.md](docs/RELEASE.md).

## Code signing policy

Setup files are signed with a free certificate provided by the SignPath Foundation and the SignPath.io service (application in progress; until it is approved, releases are unsigned and Windows may show an "unknown publisher" warning). Only files built by GitHub Actions from the source code in this repository are signed. Only the repository owner approves a signing request. The application does not collect user data; see [PRIVACY.en.md](PRIVACY.en.md).

## Licences

PackWhisper is released under the [MIT License](LICENSE).

Third-party libraries and their licences are listed in [THIRD_PARTY_NOTICES.en.md](THIRD_PARTY_NOTICES.en.md). Npcap is not distributed with the app, in line with the Npcap licence.
