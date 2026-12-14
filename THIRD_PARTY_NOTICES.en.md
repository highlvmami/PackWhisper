# Third-party notices

The Turkish version is [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Each dependency was added for a reason. When you add a new dependency, write its reason and licence in this table.

## .NET (NuGet)

| Package | Version | Licence | Why |
|---|---|---|---|
| [SharpPcap](https://github.com/dotpcap/sharppcap) | 6.3.1 | MIT | Live capture through Npcap/libpcap (A1) |
| [PacketDotNet](https://github.com/dotpcap/packetnet) | 1.4.8 | MPL-2.0 | A dependency of SharpPcap (link layer types). Our own dissectors are written at byte level so they can report field byte offsets (C2/C9). |
| [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) | 1.0.4370.26 | Microsoft WebView2 SDK licence (BSD-3 like) | Shows the interface inside the app window |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) | 8.0.34 | MIT | Local settings database (O4) |
| SQLitePCLRaw (bundle_e_sqlite3, a dependency of Microsoft.Data.Sqlite) | 2.1.x | Apache-2.0 | SQLite native library |
| [SQLite](https://sqlite.org) | — | Public domain | Database engine |
| [Serilog.AspNetCore](https://github.com/serilog/serilog-aspnetcore) | 8.0.3 | Apache-2.0 | Structured logging |
| [Serilog.Sinks.File](https://github.com/serilog/serilog-sinks-file) | 8.0.0 | Apache-2.0 | Rolling log files |
| ASP.NET Core / .NET | 8.0 | MIT | In-app server, SignalR, WPF |
| [System.Text.Json](https://github.com/dotnet/runtime) | 8.0.5 | MIT | Reading the manifest in the setup wizard (.NET Framework 4.8) |
| [System.Net.Http.Json](https://github.com/dotnet/runtime) | 8.0.1 | MIT | Downloading JSON in the setup wizard |
| [Costura.Fody](https://github.com/Fody/Costura) / [Fody](https://github.com/Fody/Fody) | 6.0.0 / 6.9.2 | MIT | Embeds the setup wizard's libraries in a single exe (build time only) |
| [PolySharp](https://github.com/Sergio0694/PolySharp) | 1.15.0 | MIT | Lets newer C# features compile on .NET Framework 4.8 (build time only, generates source) |

Tests only: xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), xunit.runner.visualstudio (Apache-2.0).

## Interface (npm)

| Package | Licence | Why |
|---|---|---|
| [@microsoft/signalr](https://www.npmjs.com/package/@microsoft/signalr) | MIT | Live event stream client |
| d3-scale, d3-axis, d3-selection, d3-shape, d3-force, d3-geo, d3-zoom, d3-array, d3-drag, d3-transition | ISC | Charts, the map and the connection graph |
| [topojson-client](https://www.npmjs.com/package/topojson-client) | ISC | Decoding map data |
| [world-atlas](https://www.npmjs.com/package/world-atlas) (Natural Earth) | ISC, data is public domain | Drawing the world map |
| [gifenc](https://www.npmjs.com/package/gifenc) | MIT | Animated GIF export |
| Vite, TypeScript, Vitest, jsdom (development only) | MIT | Build and test |

## IP location data

The country information uses the [DB-IP Lite Country](https://db-ip.com/db/download/ip-to-country-lite) data
(CC BY 4.0, attribution: "IP Geolocation by DB-IP"). The data is compiled into `content/geoip` at release time
by `scripts/geoip/build_geoip.py`. Lookups happen entirely on your computer and no address is sent out;
private and local addresses are never located.

## Vendor (OUI) data

To show the device vendor in local network discovery, the IEEE OUI registry is taken from the
[oui-data](https://github.com/silverwind/oui-data) package (BSD-2-Clause) and compiled into
`content/oui` at release time by `scripts/oui/build_oui.py`. Lookups happen on your computer.

The tracker list (`content/trackers/trackers.json`) is a small list written for PackWhisper; it contains known advertising, analytics and telemetry domain names and does not copy a third-party list. Anyone who wants to use a larger open list can put their own file in the data folder; the licence and attribution of that list belong to the person who adds it.

To be added in later stages (not added yet): QuestPDF (its licence terms will be evaluated when it is added).

## Npcap
The free licence of [Npcap](https://npcap.com) does not allow redistribution with the app or silent installation.
PackWhisper does not include Npcap; it points the user to the official download page.
