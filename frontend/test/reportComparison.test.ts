import { describe, expect, it } from 'vitest';
import { buildReportHtml, comparisonHtml, type ReportData } from '../src/report';
import type { CaptureSummary, Comparison } from '../src/analysisTypes';

const summary = (label: string, bytes: number, rtt: number): CaptureSummary => ({
  label, durationSeconds: 60, packets: 100, connections: 4, bytes, apps: {}, countries: {}, protocols: {}, domains: {}, avgRttMs: rtt, retransmissionPercent: null, quality: 80,
});

const comparison = (): Comparison => ({
  a: summary('VPN <off>', 1000, 10),
  b: summary('VPN on', 2000, 40),
  apps: [
    { key: 'chrome.exe', a: 1000, b: 2000, delta: 1000, change: 'changed' },
    { key: 'same.exe', a: 5, b: 5, delta: 0, change: 'same' },
    { key: 'vpn.exe', a: 0, b: 800, delta: 800, change: 'added' },
  ],
  countries: [], protocols: [], domains: [],
});

describe('report comparison', () => {
  it('shows both captures, escapes labels and hides unchanged rows', () => {
    const html = comparisonHtml(comparison());
    expect(html).toContain('VPN &lt;off&gt;');
    expect(html).toContain('chrome.exe');
    expect(html).toContain('vpn.exe');
    expect(html).not.toContain('same.exe');
  });

  it('adds the section to the report only when a comparison exists', () => {
    const base: ReportData = {
      label: 'x.pcap', generated: new Date('2026-12-16T10:00:00Z'), summary: summary('x', 1, 1), quality: null,
      findings: [], plaintext: [], hierarchy: [], conversations: [], talk: [], expert: [],
    };
    expect(buildReportHtml(base)).not.toContain('VPN on');
    expect(buildReportHtml({ ...base, comparison: comparison() })).toContain('VPN on');
  });
});
