import { describe, expect, it } from 'vitest';
import { explain, explainField, explainKeys, explainNote } from '../src/explain';
import { setLanguage, t } from '../src/i18n';

// Must match PackWhisper.Plugin.Abstractions.NetEventKind.
const EVENT_KINDS = [
  'DnsQuery', 'DnsResponse', 'TcpSyn', 'TcpSynAck', 'TcpHandshakeComplete', 'TcpData', 'TcpAck', 'TcpDuplicateAck',
  'TcpRetransmission', 'TcpZeroWindow', 'TcpWindowUpdate', 'TcpFin', 'TcpReset', 'TcpConnectionClosed', 'TcpFastRetransmission',
  'TcpOutOfOrder', 'TlsClientHello', 'TlsServerHello', 'QuicDetected', 'HttpRequest', 'HttpResponse', 'ArpRequest', 'ArpReply',
  'IcmpEchoRequest', 'IcmpEchoReply', 'IcmpTimeExceeded', 'IcmpDestinationUnreachable', 'IcmpOther', 'DhcpDiscover', 'DhcpOffer',
  'DhcpRequest', 'DhcpAck', 'DhcpOther', 'UdpDatagram', 'RttSample', 'SuspiciousActivity',
];
const PROTOCOLS = ['eth', 'ipv4', 'ipv6', 'arp', 'icmp', 'icmpv6', 'tcp', 'udp', 'dns', 'dhcp', 'tls', 'quic', 'http', 'data'];

describe('"Bu ne demek?" content (E1)', () => {
  it('both languages have the same entries', () => {
    for (const section of ['protocols', 'fields', 'events', 'notes', 'connection'] as const) {
      expect(explainKeys('en', section).sort()).toEqual(explainKeys('tr', section).sort());
    }
  });

  it('every NetEvent kind and protocol is explained, with a Kurose section', () => {
    for (const kind of EVENT_KINDS) {
      const e = explain('events', kind);
      expect(e, kind).not.toBeNull();
      expect(e!.kurose).toMatch(/^\d+(\.\d+)*$/);
      expect(t(`events.${kind}`)).not.toBe(`events.${kind}`);
    }
    for (const p of PROTOCOLS) expect(explain('protocols', p), p).not.toBeNull();
  });

  it('every analysis note is explained', () => {
    for (const note of ['tcp.retransmission', 'tcp.fastRetransmission', 'tcp.outOfOrder', 'tcp.lostSegment', 'tcp.dupAck#3', 'tcp.zeroWindow', 'tcp.windowUpdate', 'tcp.keepAlive']) {
      expect(explainNote(note), note).not.toBeNull();
    }
  });

  it('fields fall back to their parent, then to the protocol', () => {
    expect(explainField('tcp.flags.syn')?.title).toBe('SYN');
    expect(explainField('tcp.option.mss')?.title).toBe('MSS');
    expect(explainField('tcp.flags.ns')?.title).toBe(explainField('tcp.flags')?.title);
    expect(explainField('dhcp.option', 'dhcp')?.title).toBe(explain('protocols', 'dhcp')?.title);
  });

  it('follows the UI language', () => {
    setLanguage('en');
    expect(explain('events', 'TcpSyn')?.title).toBe('SYN: connection request');
    setLanguage('tr');
    expect(explain('events', 'TcpSyn')?.title).toBe('SYN: bağlantı isteği');
  });
});
