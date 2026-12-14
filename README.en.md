<p align="center">
  <img src="docs/images/banner.png" alt="PackWhisper" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe"><b>Download the setup wizard (Windows, about 0.7 MB)</b></a>
  &nbsp;·&nbsp;
  <a href="README.md">Türkçe</a>
</p>

PackWhisper captures your computer's real network traffic and explains it the way a networking textbook would. When you visit a site you see the TCP handshake drawn as arrows, a packet's layers as nested boxes, and every field explained in plain language. Packet contents are never saved, there is no telemetry, and everything stays on your computer.

## What it does

- **Capture and open.** Live capture through Npcap, or open pcap and pcapng files. Demo captures let you try it without Npcap. Capture filters (BPF) show what they mean as you type.
- **Visualise.** Connections as arrow diagrams, packets as nested layers linked to a hex view, throughput and latency charts, a world map with traceroute, and a relationship graph.
- **Understand.** An explanation panel for the selected packet, field or connection, a glossary, and step-by-step lessons with quizzes. There are no points or badges.
- **Analyse.** Wireshark-style display filters, follow stream, expert information, conversation and endpoint tables, protocol hierarchy, packet comparison, marks and time references, alerts during live capture, and a network health history.
- **Experiment.** A lab with deterministic simulations (TCP, packet loss, routing, NAT, switching, DNS caching, HTTP versions) and tools (ping, DNS lookup, traceroute, subnet calculator, local network discovery with your consent, vendor lookup).
- **Go deeper.** Decrypt TLS with an SSLKEYLOGFILE key log, extract files from HTTP and HTTPS, analyse RTP calls (loss, jitter, G.711 audio export), and watch a packet being wrapped and unwrapped layer by layer.
- **Share safely.** Anonymised export with consistent pseudonyms and zeroed payloads, and a printable report.
- **Work like a pro.** Menus, a command palette (Ctrl+K), dockable panels, colouring rules, a column editor, profiles with export and import, plugins, and a command line tool called `pwhisper` that can also merge, split and time-shift captures, record into ring files from several interfaces, and read a capture stream from another machine over ssh.

The interface is available in Turkish and English. A [user guide](https://highlvmami.github.io/PackWhisper/en/) covers every part.

## Install

Download and run the [setup wizard](https://github.com/highlvmami/PackWhisper/releases/latest/download/PackWhisper-Setup.exe). It is small because it downloads the app during setup. Live capture needs [Npcap](https://npcap.com/#download); PackWhisper never installs it silently or bundles it, and everything else works without it.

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

See [PRIVACY.md](PRIVACY.md) and [SECURITY.md](SECURITY.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Architecture notes are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), the plugin guide in [docs/PLUGINS.md](docs/PLUGINS.md) and the release process in [docs/RELEASE.md](docs/RELEASE.md).

## Licences

PackWhisper is released under the [MIT License](LICENSE).

Third-party libraries and their licences are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Npcap is not distributed with the app, in line with the Npcap licence.
