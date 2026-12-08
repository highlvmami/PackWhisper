import { describe, expect, it } from 'vitest';
import { FILTER_FIELDS, parseFilter, rowTarget } from '../src/filter';
import type { PacketRow } from '../src/types';

const syn: PacketRow = { n: 7, t: 0, src: '192.168.1.20', dst: '93.184.216.34', proto: 'TCP', len: 74, info: '', srcPort: 50000, dstPort: 443, flags: ['SYN'] };
const dns: PacketRow = { n: 8, t: 1, src: '192.168.1.20', dst: '8.8.8.8', proto: 'DNS', len: 80, info: '', srcPort: 53000, dstPort: 53, domain: 'www.example.com' };
const big: PacketRow = { n: 9, t: 2, src: '93.184.216.34', dst: '192.168.1.20', proto: 'TLS', len: 1514, info: '', srcPort: 443, dstPort: 50000, flags: ['ACK', 'PSH'] };

function test(expr: string, row: PacketRow, app: string | null = null): boolean {
  const parsed = parseFilter(expr);
  if (!parsed.ok) throw new Error(`${expr}: ${parsed.error} ${parsed.token}`);
  return parsed.test(rowTarget(row, { app }));
}

describe('Wireshark-style filter expressions (P5)', () => {
  it('compares addresses, with CIDR blocks', () => {
    expect(test('ip.addr == 93.184.216.34', syn)).toBe(true);
    expect(test('ip.src == 93.184.216.34', syn)).toBe(false);
    expect(test('ip.dst == 93.184.216.34', syn)).toBe(true);
    expect(test('ip.addr == 192.168.0.0/16', syn)).toBe(true);
    expect(test('ip.addr == 10.0.0.0/8', syn)).toBe(false);
    expect(test('ip.addr != 8.8.8.8', syn)).toBe(true);
    expect(test('ip.addr != 8.8.8.8', dns)).toBe(false);
  });

  it('compares ports, lengths and numbers', () => {
    expect(test('tcp.port == 443', syn)).toBe(true);
    expect(test('tcp.dstport == 443 && tcp.srcport == 50000', syn)).toBe(true);
    expect(test('udp.port == 53', dns)).toBe(true);
    expect(test('tcp.port == 53', dns)).toBe(false);
    expect(test('frame.len > 1000', big)).toBe(true);
    expect(test('frame.len > 1000', syn)).toBe(false);
    expect(test('frame.len >= 74 and frame.len <= 80', syn)).toBe(true);
    expect(test('frame.number < 8', syn)).toBe(true);
  });

  it('knows TCP flags, bare and compared', () => {
    expect(test('tcp.flags.syn == 1', syn)).toBe(true);
    expect(test('tcp.flags.syn', syn)).toBe(true);
    expect(test('tcp.flags.syn', big)).toBe(false);
    expect(test('tcp.flags.ack == 1 && tcp.flags.psh == 1', big)).toBe(true);
    expect(test('tcp.flags.syn == 0', dns)).toBe(false);
  });

  it('matches names with contains and matches', () => {
    expect(test('dns.qry.name contains "example"', dns)).toBe(true);
    expect(test('dns.qry.name contains "nothing"', dns)).toBe(false);
    expect(test('dns.qry.name matches "^www\\..*\\.com$"', dns)).toBe(true);
    expect(test('app.name == chrome', syn, 'Chrome')).toBe(true);
    expect(test('dns.qry.name', dns)).toBe(true);
  });

  it('groups with parentheses and mixes with the older words', () => {
    expect(test('(tcp.port == 443 or udp.port == 53) && frame.len < 100', dns)).toBe(true);
    expect(test('!(tcp.port == 443)', dns)).toBe(true);
    expect(test('not tcp.port == 443', syn)).toBe(false);
    expect(test('tcp && port:443', syn)).toBe(true);
    expect(test('dns or tcp.port == 443', syn)).toBe(true);
    expect(test('host:example.com && frame.len > 10', dns)).toBe(true);
  });

  it('reports what is wrong', () => {
    expect(parseFilter('tcp.nope == 1')).toMatchObject({ ok: false, error: 'filter.errors.unknownField' });
    expect(parseFilter('tcp.port ==')).toMatchObject({ ok: false, error: 'filter.errors.missingValue' });
    expect(parseFilter('(tcp.port == 1')).toMatchObject({ ok: false, error: 'filter.errors.unbalanced' });
    expect(parseFilter('tcp.port == 1)')).toMatchObject({ ok: false, error: 'filter.errors.unbalanced' });
    expect(parseFilter('tcp.port = 1')).toMatchObject({ ok: false, error: 'filter.errors.badOperator' });
    expect(parseFilter('dns.qry.name matches "("')).toMatchObject({ ok: false, error: 'filter.errors.badRegex' });
    expect(parseFilter('frame.len > abc')).toMatchObject({ ok: false, error: 'filter.errors.badValue' });
    expect(parseFilter('dns.qry.name contains "x')).toMatchObject({ ok: false, error: 'filter.errors.unclosedQuote' });
    expect(parseFilter('tcp.port == 1 &&')).toMatchObject({ ok: false, error: 'filter.errors.dangling' });
  });

  it('lists the field names for suggestions', () => {
    expect(FILTER_FIELDS).toContain('tcp.flags.syn');
    expect(FILTER_FIELDS).toContain('ip.addr');
  });
});

import { asciiView, changeLabel, decodeBase64, hexDump, parseSummary, phaseSpan, qualityClass, rangeStart, utf8View } from '../src/analysisFormat';

describe('analysis helpers (F, N, P6)', () => {
  it('decodes payload bytes and shows them as ASCII, UTF-8 or hex', () => {
    const bytes = decodeBase64(btoa('GET /\r\n\u0001ab'));
    expect(asciiView(bytes)).toBe('GET /\r\n.ab');
    expect(utf8View(new TextEncoder().encode('çay'))).toBe('çay');
    const dump = hexDump(new TextEncoder().encode('GET / HTTP/1.1\r\nHost'));
    expect(dump.split('\n')).toHaveLength(2);
    expect(dump.startsWith('00000000  47 45 54 20 2f 20')).toBe(true);
    expect(dump).toContain('GET / HTTP/1.1..');
  });

  it('lays out waterfall phases inside the bar', () => {
    expect(phaseSpan({ id: 'tcp', startMs: 50, durationMs: 25, estimated: false }, 100)).toEqual({ left: 50, width: 25 });
    expect(phaseSpan({ id: 'tcp', startMs: 99.9, durationMs: 50, estimated: false }, 100).width).toBeCloseTo(0.1, 1);
    expect(phaseSpan({ id: 'dns', startMs: 0, durationMs: 0, estimated: false }, 100).width).toBe(0.6);
    expect(phaseSpan({ id: 'dns', startMs: 0, durationMs: 5, estimated: false }, 0)).toEqual({ left: 0, width: 100 });
  });

  it('maps time ranges, scores and changes', () => {
    expect(rangeStart(600_000, 5)).toBe(300_000);
    expect(rangeStart(600_000, 0)).toBeUndefined();
    expect(qualityClass(92)).toBe('q-excellent');
    expect(qualityClass(70)).toBe('q-good');
    expect(qualityClass(55)).toBe('q-fair');
    expect(qualityClass(10)).toBe('q-poor');
    expect(qualityClass(null)).toBe('q-unknown');
    expect(changeLabel(100, 150)).toBe('+50 %');
    expect(changeLabel(100, 60)).toBe('−40 %');
    expect(changeLabel(0, 5)).toBe('+');
    expect(changeLabel(5, 0)).toBe('−100 %');
  });

  it('accepts a saved summary and rejects other files', () => {
    const ok = parseSummary('{"label":"x","bytes":10,"apps":{},"countries":{},"protocols":{},"domains":{}}');
    expect(ok.label).toBe('x');
    expect(() => parseSummary('{"hello":1}')).toThrow();
    expect(() => parseSummary('not json')).toThrow();
  });
});
