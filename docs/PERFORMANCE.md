# Performance notes

Measured on the build container with a synthetic capture of 500,000 TCP packets (135 MB file, 2,000 connections), default ring buffer of 500 MB.

Memory per stored packet, with 100,000 packets decoded and tracked:

| Step | Bytes per packet |
| --- | --- |
| Raw frame (270 bytes of data) | 355 |
| Decoded, with every protocol field | 4,844 |
| Stored (field trees dropped, repeated strings and addresses shared) | 799 |
| Event produced by connection tracking | 698 |

Stored packets keep the layer names, offsets and the one summary the packet list shows. The full field tree is decoded again from the raw bytes when the detail view or a custom column asks for it (`PacketStore.LayersOf`), which costs well under a millisecond per packet.

Result: the 500,000-packet file loads in about 23 seconds (about 21,000 packets per second) and the live heap stays near the configured limit. The memory estimate used by the ring buffer is within about 15 % of the measured heap. Before this change the same file took 40 seconds and kept only 100,000 packets inside the same limit.

## Packets per second

`ThroughputTests` pushes 60,000 TCP packets through decoding, connection tracking and the ring buffer. A debug build on the build container handles about 19,000 packets per second, almost four times the 5,000 packets per second target; the test fails below 10,000 so a slow machine still passes while a real regression does not. The UI receives rows in batches and, under load, samples them (the reduced profile), so the list stays responsive.

## Accessibility

Besides the dark and light themes there is a high contrast theme (black background, white borders, thicker outlines). The "Follow system" setting switches to it when Windows asks for more contrast. Every control can be reached with the keyboard: menus with F10, the command palette with Ctrl+K, lists with the arrow keys, and each dialog closes with Esc.
