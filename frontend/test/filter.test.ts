import { describe, expect, it } from 'vitest';
import { connectionTarget, parseFilter, rowTarget } from '../src/filter';
import type { ConnectionInfo, PacketRow } from '../src/types';

const row = (over: Partial<PacketRow>): PacketRow => ({
  n: 1, t: 0, src: '192.168.1.10', dst: '93.184.216.34', proto: 'TCP', len: 60, info: '', srcPort: 51000, dstPort: 443, flags: ['ACK'], ...over,
});

function matches(filter: string, r: PacketRow): boolean {
  const parsed = parseFilter(filter);
  if (!parsed.ok) throw new Error(parsed.error);
  return parsed.test(rowTarget(r));
}

describe('display filter (G1)', () => {
  it('empty filter matches everything', () => {
    const p = parseFilter('   ');
    expect(p.ok && p.empty).toBe(true);
  });

  it('matches protocols, including the transport under an application protocol', () => {
    expect(matches('dns', row({ proto: 'DNS', flags: null, dstPort: 53 }))).toBe(true);
    expect(matches('udp', row({ proto: 'DNS', flags: null, dstPort: 53 }))).toBe(true);
    expect(matches('tcp', row({ proto: 'TLS' }))).toBe(true);
    expect(matches('dns', row({}))).toBe(false);
    expect(matches('ipv6', row({ src: 'fe80::1', dst: 'fe80::2' }))).toBe(true);
  });

  it('port, host and ip terms', () => {
    expect(matches('port:443', row({}))).toBe(true);
    expect(matches('port:80', row({}))).toBe(false);
    expect(matches('host:example', row({ domain: 'www.example.com' }))).toBe(true);
    expect(matches('host:93.184', row({}))).toBe(true);
    expect(matches('ip:192.168.1.10', row({}))).toBe(true);
  });

  it('events from analysis notes and flags', () => {
    expect(matches('event:retransmission', row({ notes: ['tcp.retransmission'] }))).toBe(true);
    expect(matches('event:dupack', row({ notes: ['tcp.dupAck#3'] }))).toBe(true);
    expect(matches('event:problem', row({ notes: ['tcp.dupAck#3'] }))).toBe(true);
    expect(matches('event:problem', row({ notes: ['tcp.windowUpdate'] }))).toBe(false);
    expect(matches('rst', row({ flags: ['RST', 'ACK'] }))).toBe(true);
    expect(matches('event:syn', row({ flags: ['SYN'] }))).toBe(true);
  });

  it('not, and, or', () => {
    const dns = row({ proto: 'DNS', flags: null, dstPort: 53 });
    expect(matches('!dns', dns)).toBe(false);
    expect(matches('not tcp', dns)).toBe(true);
    expect(matches('udp port:53', dns)).toBe(true);
    expect(matches('udp && port:80', dns)).toBe(false);
    expect(matches('port:80 or port:53', dns)).toBe(true);
    expect(matches('tcp || dns', dns)).toBe(true);
  });

  it('reports errors with the offending token', () => {
    expect(parseFilter('dnss')).toMatchObject({ ok: false, error: 'filter.errors.unknownWord', token: 'dnss' });
    expect(parseFilter('port:99999')).toMatchObject({ ok: false, error: 'filter.errors.badPort' });
    expect(parseFilter('color:red')).toMatchObject({ ok: false, error: 'filter.errors.unknownKey' });
    expect(parseFilter('dns or')).toMatchObject({ ok: false, error: 'filter.errors.dangling' });
    expect(parseFilter('event:boom')).toMatchObject({ ok: false, error: 'filter.errors.unknownEvent' });
  });

  it('app: never matches unknown applications (A5 arrives in stage 5)', () => {
    expect(matches('app:chrome', row({}))).toBe(false);
  });

  it('works on connections', () => {
    const c: ConnectionInfo = {
      key: 'k', transport: 'tcp', client: { address: '192.168.1.10', port: 51000 }, server: { address: '93.184.216.34', port: 443 },
      domain: null, firstSeen: 0, lastSeen: 0, packets: 10, bytesFromClient: 1, bytesFromServer: 2, protocols: ['tcp', 'tls'],
      clientState: 'Established', serverState: 'Established', midStream: false, closed: false, reset: false, retransmissions: 2,
      duplicateAcks: 0, rttAverageMs: 10, tlsServerName: 'example.com', tlsVersion: 'TLS 1.3', quicVersion: null, app: 'chrome.exe',
    };
    const test = (f: string) => { const p = parseFilter(f); return p.ok && p.test(connectionTarget(c)); };
    expect(test('tls host:example.com')).toBe(true);
    expect(test('event:retransmission')).toBe(true);
    expect(test('app:chrome')).toBe(true);
    expect(test('udp')).toBe(false);
  });
});
