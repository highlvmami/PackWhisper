"""Generates the demo captures in content/demo-pcaps (I1).

Pure standard library and deterministic. Every address comes from the documentation ranges
(RFC 5737 / 3849), so the files contain no real traffic and no personal data.

Usage: python scripts/demo/make_demo.py
"""
from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts" / "fixtures"))
import make_fixtures as f  # noqa: E402

OUT = ROOT / "content" / "demo-pcaps"


def lossy_download():
    """A download where one segment is lost: duplicate ACKs, then a retransmission."""
    c, s = "192.0.2.10", "198.51.100.20"
    cport, sport = 52400, 80
    cseq, sseq = 2_000_000, 7_000_000
    mss = 1000

    def c2s(seq, ack, flags, payload=b"", options=b""):
        t = f.tcp(cport, sport, seq, ack, flags, options=options, payload=payload,
                  pseudo=f.pseudo4(c, s, 6, 20 + len(options) + (-len(options) % 4) + len(payload)))
        return f.ether(f.CLIENT_MAC, f.SERVER_MAC, 0x0800, f.ipv4(c, s, 6, t))

    def s2c(seq, ack, flags, payload=b"", options=b""):
        t = f.tcp(sport, cport, seq, ack, flags, window=65160, options=options, payload=payload,
                  pseudo=f.pseudo4(s, c, 6, 20 + len(options) + (-len(options) % 4) + len(payload)))
        return f.ether(f.SERVER_MAC, f.CLIENT_MAC, 0x0800, f.ipv4(s, c, 6, t, ttl=57))

    request = b"GET /big.bin HTTP/1.1\r\nHost: files.example.test\r\n\r\n"
    frames = [
        c2s(cseq, 0, f.SYN, options=f.SYN_OPTIONS),
        s2c(sseq, cseq + 1, f.SYN | f.ACK, options=b"\x02\x04\x05\xb4\x04\x02\x01\x03\x03\x07"),
        c2s(cseq + 1, sseq + 1, f.ACK),
        c2s(cseq + 1, sseq + 1, f.PSH | f.ACK, request),
    ]
    ack_c = cseq + 1 + len(request)
    seq = sseq + 1
    chunks = [bytes([65 + i]) * mss for i in range(8)]
    lost = 3
    for i, chunk in enumerate(chunks):
        # Captured at the sender: the lost segment is seen leaving, but the client never acknowledges it.
        frames.append(s2c(seq + i * mss, ack_c, f.ACK, chunk))
        # The client keeps acknowledging the last in-order byte (duplicate ACKs after the gap).
        acked = seq + (min(i, lost - 1) + 1) * mss if i >= lost else seq + (i + 1) * mss
        if i != lost:
            frames.append(c2s(ack_c, acked, f.ACK))
    frames.append(s2c(seq + lost * mss, ack_c, f.ACK, chunks[lost]))          # retransmission
    frames.append(c2s(ack_c, seq + len(chunks) * mss, f.ACK))
    end = seq + len(chunks) * mss
    frames += [
        c2s(ack_c, end, f.FIN | f.ACK),
        s2c(end, ack_c + 1, f.FIN | f.ACK),
        c2s(ack_c + 1, end + 1, f.ACK),
    ]
    return frames


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    f.write_pcap(OUT / "web-visit.pcap", f.tcp_conversation_v4(), step_us=40_000)
    f.write_pcap(OUT / "protocol-mix.pcap", f.protocol_mix_v4(), step_us=60_000)
    f.write_pcap(OUT / "lossy-download.pcap", lossy_download(), step_us=25_000)
    f.write_pcapng(OUT / "ipv6-handshake.pcapng", f.tcp_handshake_v6(), step_ns=30_000_000)
    for p in sorted(OUT.iterdir()):
        print(f"{p.name}: {p.stat().st_size} bytes")


if __name__ == "__main__":
    main()
