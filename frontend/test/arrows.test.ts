import { describe, expect, it } from 'vitest';
import { buildArrows, summarize } from '../src/arrows';
import type { NetEventDto } from '../src/types';

let seq = 0;
function tcp(n: number, kind: string, fromClient: boolean, flags: string[], relSeq: number, relAck: number | null, len = 0): NetEventDto {
  return {
    seq: seq++, kind, t: 1000 + n, connection: 'c', direction: fromClient ? 'outbound' : 'inbound', packets: [n], summary: '',
    details: { flags, rawSeq: 0, rawAck: 0, relativeSeq: relSeq, relativeAck: relAck, payloadLength: len, window: 64240, clientState: '', serverState: '', fromClient, duplicateAckCount: 0 },
  };
}
const extra = (n: number, kind: string, message?: Record<string, unknown>): NetEventDto => ({
  seq: seq++, kind, t: 1000 + n, connection: 'c', direction: 'outbound', packets: [n], summary: '', details: message ? { message } : null,
});
const text = (a: ReturnType<typeof buildArrows>[number]) => a.label.map((p) => ('text' in p ? p.text : `<${p.key}>`)).join(' ');

describe('arrow diagram builder (C1)', () => {
  it('draws the three-way handshake like the textbook', () => {
    const arrows = buildArrows([
      tcp(1, 'TcpSyn', true, ['SYN'], 0, null),
      tcp(2, 'TcpSynAck', false, ['SYN', 'ACK'], 0, 1),
      tcp(3, 'TcpAck', true, ['ACK'], 1, 1),
      extra(3, 'TcpHandshakeComplete'),
    ]);
    expect(arrows.map((a) => a.fromClient)).toEqual([true, false, true]);
    expect(text(arrows[0])).toBe('SYN seq=0');
    expect(text(arrows[1])).toBe('SYN-ACK seq=0 ack=1');
    expect(text(arrows[2])).toBe('ACK ack=1');
    expect(arrows.map((a) => a.category)).toEqual(['handshake', 'handshake', 'handshake']);
    expect(arrows[2].kinds).toEqual(['TcpAck', 'TcpHandshakeComplete']);
  });

  it('colours data, ACK, retransmission, FIN and RST', () => {
    const arrows = buildArrows([
      tcp(4, 'TcpData', true, ['PSH', 'ACK'], 1, 1, 100),
      tcp(5, 'TcpAck', false, ['ACK'], 1, 101),
      tcp(6, 'TcpRetransmission', true, ['PSH', 'ACK'], 1, 1, 100),
      tcp(7, 'TcpFin', true, ['FIN', 'ACK'], 101, 1),
      tcp(8, 'TcpReset', false, ['RST'], 1, null),
    ]);
    expect(arrows.map((a) => a.category)).toEqual(['data', 'ack', 'retransmission', 'fin', 'reset']);
    expect(text(arrows[0])).toBe('ACK seq=1 ack=1 len=100');
    expect(text(arrows[2])).toBe('<analysis.tcp.retransmission> ACK seq=1 ack=1 len=100');
  });

  it('labels application messages: TLS SNI, DNS name, HTTP request line', () => {
    const arrows = buildArrows([
      tcp(10, 'TcpData', true, ['PSH', 'ACK'], 1, 1, 517),
      extra(10, 'TlsClientHello', { isClientHello: true, serverName: 'example.com' }),
      extra(11, 'DnsQuery', { questions: [{ name: 'example.org', type: 'A' }] }),
      extra(12, 'HttpRequest', { method: 'GET', target: '/index.html' }),
    ]);
    expect(arrows[0].category).toBe('tls');
    expect(text(arrows[0])).toContain('<events.TlsClientHello> example.com');
    expect(arrows[1].category).toBe('dns');
    expect(text(arrows[1])).toBe('<events.DnsQuery> example.org');
    expect(text(arrows[2])).toBe('<events.HttpRequest> GET /index.html');
    expect(arrows[1].fromClient).toBe(true);
  });

  it('server responses go from right to left', () => {
    const [a] = buildArrows([{ ...extra(20, 'DnsResponse', { questions: [{ name: 'x' }] }), direction: 'inbound' }]);
    expect(a.fromClient).toBe(false);
  });

  it('summarises long runs of plain data and keeps problems visible', () => {
    const events = [tcp(1, 'TcpSyn', true, ['SYN'], 0, null)];
    for (let i = 0; i < 6; i++) events.push(tcp(10 + i, 'TcpData', false, ['ACK'], 1 + i * 1000, 1, 1000));
    events.push(tcp(20, 'TcpRetransmission', false, ['ACK'], 1, 1, 1000));
    const all = buildArrows(events);
    const folded = summarize(all, 4);
    expect(folded).toHaveLength(3);
    expect(folded[1].summary).toMatchObject({ count: 6, bytes: 6000 });
    expect(folded[1].label[0]).toMatchObject({ key: 'arrows.summaryData', args: { count: 6 } });
    expect(folded[2].category).toBe('retransmission');
    // Expanding the run shows every arrow again.
    expect(summarize(all, 4, new Set([String(folded[1].packet)]))).toHaveLength(8);
  });
});
