import { describe, expect, it } from 'vitest';
import { buildReportHtml, flattenHierarchy, type ReportData } from '../src/report';
import tr from '../../content/i18n/tr.json';
import en from '../../content/i18n/en.json';

const data = (): ReportData => ({
  label: 'ev<ağı>.pcap',
  generated: new Date('2026-12-09T10:00:00Z'),
  summary: { label: 'x', durationSeconds: 75, packets: 1200, connections: 12, bytes: 5_000_000, apps: {}, countries: { TR: 5 }, protocols: {}, domains: { 'example.org': 3 }, avgRttMs: 12.5, retransmissionPercent: 0.4, quality: 90 },
  quality: null, findings: [], plaintext: [], expert: [],
  hierarchy: [{ protocol: 'ip', packets: 10, bytes: 100, children: [{ protocol: 'tcp', packets: 6, bytes: 80, children: [] }] }],
  conversations: [], talk: [],
});

describe('report', () => {
  it('flattens the protocol tree with indentation', () => {
    const rows = flattenHierarchy(data().hierarchy);
    expect(rows.map((r) => r.name.trim())).toEqual(['ip', 'tcp']);
    expect(rows[1].name.startsWith(' ')).toBe(true);
  });

  it('builds a complete document and escapes the file name', () => {
    const html = buildReportHtml(data());
    expect(html.startsWith('<!doctype html>')).toBe(true);
    expect(html).toContain('ev&lt;ağı&gt;.pcap');
    expect(html).not.toContain('ev<ağı>');
    expect(html).toContain('example.org');
  });

  it('has the same report keys in both languages', () => {
    const keys = (o: unknown, p = ''): string[] => Object.entries(o as Record<string, unknown>).flatMap(([k, v]) => typeof v === 'object' && v ? keys(v, `${p}${k}.`) : [`${p}${k}`]);
    expect(keys(tr.report).sort()).toEqual(keys(en.report).sort());
    expect(keys(tr.save.anon).sort()).toEqual(keys(en.save.anon).sort());
  });
});

import { sortRows, toCsv } from '../src/tableExport';

describe('table export', () => {
  it('quotes cells, guards formulas and starts with a BOM', () => {
    const csv = toCsv([{ a: 'x,y', b: '=1+1', c: 5, d: null }]);
    expect(csv.charCodeAt(0)).toBe(0xFEFF);
    expect(csv).toContain('"x,y",\'=1+1,5,');
  });

  it('sorts numbers numerically and text naturally', () => {
    expect(sortRows([{ n: 9 }, { n: 100 }, { n: 20 }], 'n', true).map((r) => r.n)).toEqual([100, 20, 9]);
    expect(sortRows([{ h: 'a10' }, { h: 'a2' }], 'h', false).map((r) => r.h)).toEqual(['a2', 'a10']);
  });
});

import { matchShortcut } from '../src/shortcuts';
import { cellText } from '../src/columns';
import type { PacketRow } from '../src/types';

describe('marking and time reference', () => {
  const key = (k: string, shift = false) => ({ key: k, ctrlKey: false, metaKey: false, shiftKey: shift, altKey: false });
  it('maps M, N, Shift+N and T', () => {
    expect(matchShortcut(key('m'), false)).toBe('markPacket');
    expect(matchShortcut(key('n'), false)).toBe('nextMark');
    expect(matchShortcut(key('N', true), false)).toBe('prevMark');
    expect(matchShortcut(key('t'), false)).toBe('timeRef');
    expect(matchShortcut(key('m'), true)).toBeNull();
  });

  it('counts the time column from the reference packet, negative before it', () => {
    const row = { n: 2, t: 1000 } as PacketRow;
    const ctx = { firstTime: 0, timeRef: 1500, app: () => null, field: () => undefined };
    expect(cellText({ id: 'time' }, row, ctx)).toBe('-0.500000');
    expect(cellText({ id: 'time' }, row, { ...ctx, timeRef: null })).toBe('1.000000');
  });
});

import { AlertEngine } from '../src/alerts';

describe('capture alerts', () => {
  const row = (n: number, proto: string): PacketRow => ({ n, t: n * 1000, src: '10.0.0.1', dst: '10.0.0.2', proto, len: 60, info: '', flags: null, notes: null } as unknown as PacketRow);
  it('fires once per cool-down and counts the matches it held back', () => {
    let now = 0;
    const engine = new AlertEngine([{ name: 'dns', filter: 'dns', enabled: true }, { name: 'off', filter: 'http', enabled: false }], 30_000, () => now);
    const first = engine.check([row(1, 'DNS'), row(2, 'DNS'), row(3, 'TCP')], () => ({}));
    expect(first.map((h) => [h.rule, h.packet, h.count])).toEqual([['dns', 1, 1]]);
    now = 31_000;
    const second = engine.check([row(4, 'DNS')], () => ({}));
    expect(second[0].count).toBe(2);
  });

  it('reports rules that do not parse and ignores them', () => {
    const engine = new AlertEngine([{ name: 'bad', filter: 'port:(', enabled: true }]);
    expect(engine.invalid).toEqual(['bad']);
    expect(engine.active).toBe(0);
  });
});

import { compileBpfPreview, previewCaptureFilter } from '../src/bpfPreview';

describe('capture filter preview', () => {
  const r = (n: number, proto: string, src: string, dst: string, srcPort?: number, dstPort?: number, flags: string[] | null = null) =>
    ({ n, t: n, proto, src, dst, srcPort, dstPort, flags, len: 100, info: '', notes: null } as unknown as PacketRow);
  const rows = [
    r(1, 'TCP', '10.0.0.5', '93.184.216.34', 50000, 443, ['ACK']),
    r(2, 'DNS', '10.0.0.5', '8.8.8.8', 40000, 53),
    r(3, 'TCP', '10.0.0.6', '10.0.0.5', 22, 50001, ['ACK']),
    r(4, 'ARP', '10.0.0.6', '10.0.0.1'),
  ];
  const count = (e: string) => previewCaptureFilter(e, rows)?.matched;

  it('counts the packets a filter would have kept', () => {
    expect(count('port 53')).toBe(1);
    expect(count('tcp port 443 or tcp port 22')).toBe(2);
    expect(count('not (tcp port 443)')).toBe(3);
    expect(count('src host 10.0.0.6')).toBe(2);
    expect(count('net 10.0.0.0/24 and tcp')).toBe(2);
    expect(count('arp || udp')).toBe(2);
    expect(count('dst port 22')).toBe(0);
  });

  it('gives no preview for syntax it does not know', () => {
    expect(compileBpfPreview('host example.com')).toBeNull();
    expect(compileBpfPreview('ether proto 0x0806')).toBeNull();
    expect(compileBpfPreview('port')).toBeNull();
  });
});

import { routeMapSvg, routePoints } from '../src/views/routeMap';

describe('traceroute route map', () => {
  it('starts at the home country and skips repeats', () => {
    const points = routePoints(['TR', 'DE', 'DE', 'US'], 'TR');
    expect(points.map((p) => p.code)).toEqual(['TR', 'DE', 'US']);
  });

  it('draws one leg per hop change and nothing for unknown countries', () => {
    const svg = routeMapSvg(['DE', 'US'], 'tr-TR');
    expect(svg.match(/class="rm-leg"/g)?.length).toBe(2);
    expect(routeMapSvg(['ZZ'], 'xx')).toBe('');
  });
});

import { diffPackets } from '../src/packetDiff';
import type { PacketDetail } from '../src/types';

describe('packet diff', () => {
  const packet = (n: number, ttl: string, bytes: number[]): PacketDetail => ({
    n, t: 0, capturedLength: bytes.length, originalLength: bytes.length, linkType: 'Ethernet', bytesBase64: btoa(String.fromCharCode(...bytes)),
    layers: [{ protocolId: 'ipv4', displayName: 'IPv4', offset: 0, headerLength: 20, totalLength: 20, summary: '', fields: [
      { key: 'ip.ttl', value: ttl, offset: 0, length: 1 }, { key: 'ip.proto', value: '6', offset: 1, length: 1 }] }],
  });

  it('lists only the fields that differ and counts differing bytes', () => {
    const d = diffPackets(packet(1, '64', [1, 2, 3, 4]), packet(2, '128', [1, 9, 3, 4, 5]));
    expect(d.differing).toBe(1);
    expect(d.rows.find((r) => r.key === 'ip.ttl')).toMatchObject({ a: '64', b: '128', same: false });
    expect(d.bytesDiffering).toBe(1);
    expect([d.lengthA, d.lengthB]).toEqual([4, 5]);
  });
});

import { average, sparkline } from '../src/healthHistory';

describe('health history', () => {
  it('averages the values that exist', () => {
    expect(average([10, null, 20])).toBe(15);
    expect(average([null])).toBeNull();
  });

  it('draws gaps for missing values and nothing for no data', () => {
    expect(sparkline([null, null])).toBe('');
    const svg = sparkline([1, null, 3, 4]);
    expect(svg.match(/M/g)?.length).toBe(2);
    expect(svg.match(/<circle/g)?.length).toBe(3);
  });
});

import { PROFILE_TEMPLATES, templatePatch } from '../src/profileTemplates';
import { parseFilter } from '../src/filter';

describe('profile templates', () => {
  it('only use filters the app can parse and have names in both languages', () => {
    for (const p of PROFILE_TEMPLATES) {
      for (const a of p.alertRules) expect(parseFilter(a.filter).ok).toBe(true);
      if (p.captureFilter) expect(compileBpfPreview(p.captureFilter)).not.toBeNull();
      expect((tr.profiles.items as Record<string, unknown>)[p.id]).toBeTruthy();
      expect((en.profiles.items as Record<string, unknown>)[p.id]).toBeTruthy();
    }
  });

  it('hands out copies so editing a rule does not change the template', () => {
    const patch = templatePatch('cafe')!;
    patch.alertRules[0].enabled = false;
    expect(templatePatch('cafe')!.alertRules[0].enabled).toBe(true);
    expect(templatePatch('nope' as never)).toBeNull();
  });
});
