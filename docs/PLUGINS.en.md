# Writing a plugin

Turkish version: [PLUGINS.md](PLUGINS.md).

## Quick start
Two working examples live in `samples/plugins/`:

- `ExampleDissector`: a template that decodes an invented protocol on UDP port 7777. Copy the folder for your own protocol and change the names and fields.
- `ExampleResetCounter`: a small analyzer that counts TCP resets.

Steps:
1. Copy `samples/plugins/ExampleDissector` and rename it.
2. In `MyProtocolDissector.cs`, write `Descriptor`, `CanDissect` and `Dissect` for your protocol.
3. Build with `dotnet build -c Release`.
4. Put the resulting DLL into the `plugins` folder next to `PackWhisper.exe` and restart the app.
5. The plugin shows up under Settings > Plugins, where you can turn it off.

To try your dissector, write a test like `tests/PackWhisper.Core.Tests/SamplePluginTests.cs`: build a fake packet with `PacketBuilder` and look at the output of `DissectionPipeline.Decode`.

## The contract
A plugin references only `PackWhisper.Plugin.Abstractions.dll`.

Rules:
- Dissectors must be stateless and thread safe.
- `ProtocolField.Offset` is the absolute byte position inside the frame, so the hex view can highlight it.
- Be robust against truncated (snaplen) data. Return a `DissectionResult.Final` instead of throwing.
- UDP and TCP payloads are announced as `udp.payload` and `tcp.payload`. Decide by port and content.
- Put shared facts into `context.Facts`; for your own values use `Facts.Extra["pluginId.name"]`.
- A protocol that spans several segments needs an `IStreamAnalyzer` (see `TlsStreamAnalyzer` and `HttpStreamAnalyzer`).
- An analyzer implements `IInsightAnalyzer`, receives every `NetEvent` in order and returns informational `Insight`s.

A plugin that fails to load never stops the app. The error is logged and the plugin is skipped.
