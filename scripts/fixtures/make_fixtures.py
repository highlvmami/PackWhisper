"""Generates the small capture files in tests/fixtures (H4).

Pure standard library, deterministic output, no real traffic: every address comes from
the documentation ranges (192.0.2.0/24, 198.51.100.0/24, 2001:db8::/32, RFC 5737/3849),
so the fixtures contain no personal data.

Usage: python scripts/fixtures/make_fixtures.py
"""
from __future__ import annotations

import struct
from pathlib import Path

OUT = Path(__file__).resolve().parents[2] / "tests" / "fixtures"
CLIENT_MAC = bytes.fromhex("02000000000a")
SERVER_MAC = bytes.fromhex("02000000000b")
BASE_TIME = 1_767_225_600  # 2026-01-01T00:00:00Z


def checksum(data: bytes) -> int:
    if len(data) % 2:
        data += b"\0"
    total = sum(struct.unpack(f"!{len(data) // 2}H", data))
    while total >> 16:
        total = (total & 0xFFFF) + (total >> 16)
    return ~total & 0xFFFF


def ipv4(src: str, dst: str, proto: int, payload: bytes, ttl: int = 64, ident: int = 1) -> bytes:
    s = bytes(map(int, src.split(".")))
    d = bytes(map(int, dst.split(".")))
    header = struct.pack("!BBHHHBBH4s4s", 0x45, 0, 20 + len(payload), ident, 0x4000, ttl, proto, 0, s, d)
    header = header[:10] + struct.pack("!H", checksum(header)) + header[12:]
    return header + payload


def ipv6_addr(text: str) -> bytes:
    import ipaddress
    return ipaddress.IPv6Address(text).packed


def ipv6(src: str, dst: str, next_header: int, payload: bytes, hop_limit: int = 64) -> bytes:
    return struct.pack("!IHBB16s16s", 6 << 28, len(payload), next_header, hop_limit, ipv6_addr(src), ipv6_addr(dst)) + payload


def tcp(sport: int, dport: int, seq: int, ack: int, flags: int, window: int = 64240, options: bytes = b"", payload: bytes = b"",
        pseudo: bytes = b"") -> bytes:
    while len(options) % 4:
        options += b"\x01"
    offset = (20 + len(options)) // 4
    header = struct.pack("!HHIIBBHHH", sport, dport, seq, ack, offset << 4, flags, window, 0, 0) + options
    segment = header + payload
    csum = checksum(pseudo + segment) if pseudo else 0
    return segment[:16] + struct.pack("!H", csum) + segment[18:]


def udp(sport: int, dport: int, payload: bytes, pseudo: bytes = b"") -> bytes:
    datagram = struct.pack("!HHHH", sport, dport, 8 + len(payload), 0) + payload
    csum = checksum(pseudo + datagram) if pseudo else 0
    return datagram[:6] + struct.pack("!H", csum or 0xFFFF) + datagram[8:]


def pseudo4(src: str, dst: str, proto: int, length: int) -> bytes:
    return bytes(map(int, src.split("."))) + bytes(map(int, dst.split("."))) + struct.pack("!BBH", 0, proto, length)


def pseudo6(src: str, dst: str, proto: int, length: int) -> bytes:
    return ipv6_addr(src) + ipv6_addr(dst) + struct.pack("!IxxxB", length, proto)


def ether(src: bytes, dst: bytes, ethertype: int, payload: bytes) -> bytes:
    frame = dst + src + struct.pack("!H", ethertype) + payload
    return frame + b"\0" * max(0, 60 - len(frame))  # minimum Ethernet frame size (padding)


SYN, ACK, PSH, FIN, RST = 0x02, 0x10, 0x08, 0x01, 0x04
SYN_OPTIONS = (
    b"\x02\x04\x05\xb4"          # MSS 1460
    + b"\x01\x03\x03\x08"        # NOP, window scale 8
    + b"\x04\x02"                # SACK permitted
    + b"\x08\x0a" + struct.pack("!II", 1000, 0)  # timestamps
)


def tcp_conversation_v4():
    c, s = "192.0.2.10", "198.51.100.20"
    cport, sport = 52344, 80
    cseq, sseq = 1_000_000, 5_000_000
    request = b"GET / HTTP/1.1\r\nHost: example.test\r\n\r\n"
    response = b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nhi"

    def c2s(seq, ack, flags, payload=b"", options=b""):
        t = tcp(cport, sport, seq, ack, flags, options=options, payload=payload,
                pseudo=pseudo4(c, s, 6, 20 + len(options) + (-len(options) % 4) + len(payload)))
        return ether(CLIENT_MAC, SERVER_MAC, 0x0800, ipv4(c, s, 6, t))

    def s2c(seq, ack, flags, payload=b"", options=b""):
        t = tcp(sport, cport, seq, ack, flags, window=65160, options=options, payload=payload,
                pseudo=pseudo4(s, c, 6, 20 + len(options) + (-len(options) % 4) + len(payload)))
        return ether(SERVER_MAC, CLIENT_MAC, 0x0800, ipv4(s, c, 6, t, ttl=57))

    dns_query = (b"\x12\x34\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00"
                 b"\x07example\x04test\x00\x00\x01\x00\x01")
    dns = ether(CLIENT_MAC, SERVER_MAC, 0x0800,
                ipv4(c, "192.0.2.53", 17, udp(53000, 53, dns_query, pseudo4(c, "192.0.2.53", 17, 8 + len(dns_query)))))
    return [
        dns,
        c2s(cseq, 0, SYN, options=SYN_OPTIONS),                               # 1. SYN
        s2c(sseq, cseq + 1, SYN | ACK, options=b"\x02\x04\x05\xb4\x04\x02\x01\x03\x03\x07"),  # 2. SYN-ACK
        c2s(cseq + 1, sseq + 1, ACK),                                         # 3. ACK -> ESTABLISHED
        c2s(cseq + 1, sseq + 1, PSH | ACK, request),
        s2c(sseq + 1, cseq + 1 + len(request), ACK),
        s2c(sseq + 1, cseq + 1 + len(request), PSH | ACK, response),
        c2s(cseq + 1 + len(request), sseq + 1 + len(response), FIN | ACK),
        s2c(sseq + 1 + len(response), cseq + 2 + len(request), FIN | ACK),
        c2s(cseq + 2 + len(request), sseq + 2 + len(response), ACK),
    ]


def dns_name(name: str) -> bytes:
    return b"".join(bytes([len(label)]) + label.encode() for label in name.split(".")) + b"\0"


def tls_client_hello(sni: str, pad: int) -> bytes:
    """ClientHello with SNI, ALPN h2, supported_versions TLS 1.3, padded so it spans two segments."""
    def ext(t: int, data: bytes) -> bytes:
        return struct.pack("!HH", t, len(data)) + data
    host = sni.encode()
    exts = ext(0, struct.pack("!HBH", len(host) + 3, 0, len(host)) + host)
    exts += ext(16, struct.pack("!H", 3) + b"\x02h2")
    exts += ext(43, b"\x02\x03\x04")
    exts += ext(21, b"\0" * pad)
    body = struct.pack("!H", 0x0303) + bytes(32) + b"\0" + struct.pack("!H", 4) + b"\x13\x01\x13\x02" + b"\x01\x00"
    body += struct.pack("!H", len(exts)) + exts
    hs = b"\x01" + len(body).to_bytes(3, "big") + body
    return b"\x16\x03\x01" + struct.pack("!H", len(hs)) + hs


def tls_server_hello() -> bytes:
    exts = struct.pack("!HHH", 43, 2, 0x0304) + struct.pack("!HHHB", 16, 5, 3, 2) + b"h2"
    body = struct.pack("!H", 0x0303) + bytes(32) + b"\0" + struct.pack("!H", 0x1301) + b"\0" + struct.pack("!H", len(exts)) + exts
    hs = b"\x02" + len(body).to_bytes(3, "big") + body
    return b"\x16\x03\x03" + struct.pack("!H", len(hs)) + hs + b"\x14\x03\x03\x00\x01\x01" + b"\x17\x03\x03\x00\x04abcd"


def dhcp(op: int, msg_type: int, xid: int, yiaddr: str = "0.0.0.0", options: bytes = b"") -> bytes:
    m = struct.pack("!BBBBIHH", op, 1, 6, 0, xid, 0, 0) + bytes(4) + bytes(map(int, yiaddr.split("."))) + bytes(8)
    m += CLIENT_MAC + bytes(10) + bytes(192) + struct.pack("!I", 0x63825363)
    return m + bytes([53, 1, msg_type]) + options + b"\xff"


def protocol_mix_v4():
    """One small capture with every stage-3 protocol: ARP, DHCP DORA, DNS (answer + NXDOMAIN), ICMP echo and
    time exceeded, TCP + TLS 1.3 hellos (ClientHello split over two segments), a retransmission and QUIC."""
    c, gw, s, dns_srv, quic = "192.0.2.10", "192.0.2.1", "198.51.100.20", "192.0.2.53", "198.51.100.30"
    frames = []

    def v4(src, dst, proto, payload, src_mac=CLIENT_MAC, dst_mac=SERVER_MAC, ttl=64):
        return ether(src_mac, dst_mac, 0x0800, ipv4(src, dst, proto, payload, ttl=ttl))

    def u(src, dst, sport, dport, payload, **kw):
        return v4(src, dst, 17, udp(sport, dport, payload, pseudo4(src, dst, 17, 8 + len(payload))), **kw)

    # ARP: who has the gateway?
    arp_req = struct.pack("!HHBBH", 1, 0x0800, 6, 4, 1) + CLIENT_MAC + bytes(map(int, c.split("."))) + bytes(6) + bytes(map(int, gw.split(".")))
    arp_rep = struct.pack("!HHBBH", 1, 0x0800, 6, 4, 2) + SERVER_MAC + bytes(map(int, gw.split("."))) + CLIENT_MAC + bytes(map(int, c.split(".")))
    frames += [ether(CLIENT_MAC, b"\xff" * 6, 0x0806, arp_req), ether(SERVER_MAC, CLIENT_MAC, 0x0806, arp_rep)]
    # DHCP DORA
    opts = bytes([1, 4, 255, 255, 255, 0, 3, 4, *map(int, gw.split(".")), 6, 4, *map(int, dns_srv.split(".")),
                  51, 4, 0, 0, 0x0e, 0x10, 54, 4, *map(int, gw.split("."))])
    frames += [u("0.0.0.0", "255.255.255.255", 68, 67, dhcp(1, 1, 0x1234)),
               u(gw, "255.255.255.255", 67, 68, dhcp(2, 2, 0x1234, c, opts), src_mac=SERVER_MAC),
               u("0.0.0.0", "255.255.255.255", 68, 67, dhcp(1, 3, 0x1234)),
               u(gw, "255.255.255.255", 67, 68, dhcp(2, 5, 0x1234, c, opts), src_mac=SERVER_MAC)]
    # DNS: A answer and NXDOMAIN
    q = dns_name("www.example.test") + b"\x00\x01\x00\x01"
    frames.append(u(c, dns_srv, 53001, 53, b"\xab\xcd\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + q))
    answer = b"\xc0\x0c\x00\x01\x00\x01" + struct.pack("!IH", 300, 4) + bytes(map(int, s.split(".")))
    frames.append(u(dns_srv, c, 53, 53001, b"\xab\xcd\x81\x80\x00\x01\x00\x01\x00\x00\x00\x00" + q + answer, src_mac=SERVER_MAC))
    nq = dns_name("missing.example.test") + b"\x00\x01\x00\x01"
    frames.append(u(c, dns_srv, 53002, 53, b"\x00\x07\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + nq))
    frames.append(u(dns_srv, c, 53, 53002, b"\x00\x07\x81\x83\x00\x01\x00\x00\x00\x00\x00\x00" + nq, src_mac=SERVER_MAC))
    # ICMP echo + time exceeded (traceroute's first hop)
    echo = lambda t: bytes([t, 0, 0, 0]) + struct.pack("!HH", 1, 1) + b"abcdefgh"
    frames += [v4(c, s, 1, echo(8)), v4(s, c, 1, echo(0), src_mac=SERVER_MAC, ttl=57)]
    quoted = ipv4(c, s, 17, udp(40000, 33434, b""), ttl=1)
    frames.append(v4(gw, c, 1, bytes([11, 0, 0, 0, 0, 0, 0, 0]) + quoted, src_mac=SERVER_MAC))
    # TCP + TLS with a split ClientHello and one retransmitted segment
    cport, cseq, sseq = 52345, 2_000_000, 7_000_000

    def c2s(seq, ack, flags, payload=b""):
        return v4(c, s, 6, tcp(cport, 443, seq, ack, flags, payload=payload, pseudo=pseudo4(c, s, 6, 20 + len(payload))))

    def s2c(seq, ack, flags, payload=b""):
        return v4(s, c, 6, tcp(443, cport, seq, ack, flags, window=65160, payload=payload,
                               pseudo=pseudo4(s, c, 6, 20 + len(payload))), src_mac=SERVER_MAC, ttl=57)

    hello = tls_client_hello("www.example.test", 1700)
    sh = tls_server_hello()
    a, b = hello[:1200], hello[1200:]
    frames += [
        c2s(cseq, 0, SYN), s2c(sseq, cseq + 1, SYN | ACK), c2s(cseq + 1, sseq + 1, ACK),
        c2s(cseq + 1, sseq + 1, ACK, a), c2s(cseq + 1 + len(a), sseq + 1, PSH | ACK, b),
        c2s(cseq + 1 + len(a), sseq + 1, PSH | ACK, b),   # retransmission of the second part
        s2c(sseq + 1, cseq + 1 + len(hello), PSH | ACK, sh),
        c2s(cseq + 1 + len(hello), sseq + 1 + len(sh), RST | ACK),
    ]
    # QUIC Initial (HTTP/3)
    initial = b"\xc3" + struct.pack("!I", 1) + b"\x08" + bytes(range(8)) + b"\x00" + bytes(1200)
    frames.append(u(c, quic, 50000, 443, initial))
    return frames


def tcp_handshake_v6():
    c, s = "2001:db8::10", "2001:db8:1::20"
    cport, sport = 50000, 443
    syn = tcp(cport, sport, 7, 0, SYN, options=b"\x02\x04\x05\xa0", pseudo=pseudo6(c, s, 6, 24))
    synack = tcp(sport, cport, 900, 8, SYN | ACK, options=b"\x02\x04\x05\xa0", pseudo=pseudo6(s, c, 6, 24))
    ack = tcp(cport, sport, 8, 901, ACK, pseudo=pseudo6(c, s, 6, 20))
    # A UDP datagram behind a Hop-by-Hop extension header (next header 0) to exercise the walker.
    hop_by_hop = bytes([17, 0]) + b"\x01\x04\x00\x00\x00\x00"  # next=UDP, len=0 (8 bytes), PadN option
    datagram = udp(5353, 5353, b"hello", pseudo6(c, "ff02::fb", 17, 13))
    return [
        ether(CLIENT_MAC, SERVER_MAC, 0x86DD, ipv6(c, s, 6, syn)),
        ether(SERVER_MAC, CLIENT_MAC, 0x86DD, ipv6(s, c, 6, synack, hop_limit=55)),
        ether(CLIENT_MAC, SERVER_MAC, 0x86DD, ipv6(c, s, 6, ack)),
        ether(CLIENT_MAC, bytes.fromhex("3333000000fb"), 0x86DD, ipv6(c, "ff02::fb", 0, hop_by_hop + datagram, hop_limit=1)),
    ]


def write_pcap(path: Path, frames: list[bytes], linktype: int = 1, step_us: int = 12_500) -> None:
    with path.open("wb") as f:
        f.write(struct.pack("<IHHiIII", 0xA1B2C3D4, 2, 4, 0, 0, 262144, linktype))
        for i, frame in enumerate(frames):
            us = i * step_us
            f.write(struct.pack("<IIII", BASE_TIME + us // 1_000_000, us % 1_000_000, len(frame), len(frame)))
            f.write(frame)


def pad4(b: bytes) -> bytes:
    return b + b"\0" * (-len(b) % 4)


def block(block_type: int, body: bytes) -> bytes:
    length = 12 + len(body)
    return struct.pack("<II", block_type, length) + body + struct.pack("<I", length)


def write_pcapng(path: Path, frames: list[bytes], step_ns: int = 3_250_000) -> None:
    shb = block(0x0A0D0D0A, struct.pack("<IHHq", 0x1A2B3C4D, 1, 0, -1))
    # IDB with if_name and if_tsresol = 9 (nanoseconds); then a second section-less comment option.
    name = b"fixture0"
    options = struct.pack("<HH", 2, len(name)) + pad4(name) + struct.pack("<HH", 9, 1) + pad4(b"\x09") + struct.pack("<HH", 0, 0)
    idb = block(0x00000001, struct.pack("<HHI", 1, 0, 262144) + options)
    blocks = [shb, idb]
    for i, frame in enumerate(frames):
        ts = (BASE_TIME * 1_000_000_000) + i * step_ns
        epb = struct.pack("<IIIII", 0, ts >> 32, ts & 0xFFFFFFFF, len(frame), len(frame)) + pad4(frame)
        blocks.append(block(0x00000006, epb))
    # An Interface Statistics Block that readers must skip.
    blocks.append(block(0x00000005, struct.pack("<III", 0, 0, 0) + struct.pack("<HH", 0, 0)))
    path.write_bytes(b"".join(blocks))


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    write_pcap(OUT / "tcp-http-ipv4.pcap", tcp_conversation_v4())
    write_pcapng(OUT / "tcp-handshake-ipv6.pcapng", tcp_handshake_v6())
    write_pcap(OUT / "protocol-mix.pcap", protocol_mix_v4())
    # Loopback capture (Npcap Loopback Adapter uses DLT_NULL): 4-byte family header, AF_INET = 2.
    loop = [struct.pack("<I", 2) + ipv4("127.0.0.1", "127.0.0.1", 6,
            tcp(60000, 8080, 1, 0, SYN, pseudo=pseudo4("127.0.0.1", "127.0.0.1", 6, 20)))]
    write_pcap(OUT / "loopback-null.pcap", loop, linktype=0)
    # A file cut off in the middle of the last record.
    data = (OUT / "tcp-http-ipv4.pcap").read_bytes()
    (OUT / "truncated.pcap").write_bytes(data[:-20])
    (OUT / "not-a-capture.txt").write_text("This is not a capture file.\n")
    for p in sorted(OUT.iterdir()):
        print(f"{p.name}: {p.stat().st_size} bytes")


if __name__ == "__main__":
    main()
