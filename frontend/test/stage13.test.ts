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
