import { describe, expect, it } from 'vitest';
import { dnsReportHtml, storyHtml, tcpHtml, timelineHtml } from '../src/views/analysisStage16';

describe('stage 16 analysis pages', () => {
  it('shows a hint instead of a table when nothing was captured', () => {
    expect(storyHtml({ verdict: 'empty', items: [] })).toContain('class="empty"');
    expect(timelineHtml({ startMs: 0, endMs: 0, bucketMs: 1, buckets: [], marks: [] })).toContain('class="empty"');
  });

  it('escapes names that come from the network', () => {
    const html = dnsReportHtml({
      queries: 1, answered: 0, failures: 1, unanswered: 0, medianMs: null, p90Ms: null,
      names: [], problems: [{ name: '<img src=x>', queries: 1, failures: 1, unanswered: 0, averageMs: null, maxMs: null }], slowest: [], encrypted: [],
    });
    expect(html).not.toContain('<img src=x>');
    expect(html).toContain('&lt;img');
  });

  it('lists only TCP connections that have findings', () => {
    const row = (host: string, findings: { severity: string; key: string; detail: string; packets: number[] }[]) =>
      ({ connection: host, host, remote: host, dataSegments: 3, rttMinMs: null, rttMedianMs: 12, rttMaxMs: null, mss: 1460, findings });
    const html = tcpHtml([row('quiet.test', []), row('lossy.test', [{ severity: 'warning', key: 'loss', detail: '2', packets: [7] }])]);
    expect(html).toContain('lossy.test');
    expect(html).not.toContain('quiet.test');
    expect(html).toContain('data-packet="7"');
  });
});
