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
