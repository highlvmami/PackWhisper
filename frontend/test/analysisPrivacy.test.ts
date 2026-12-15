import { describe, expect, it } from 'vitest';
import { appTrends, privacyHtml, type PrivacyRecord } from '../src/views/analysisPrivacy';

const rec = (apps: [string, number][]): PrivacyRecord => ({ at: '2026-12-16T00:00:00Z', durationSeconds: 60, apps: apps.map(([app, trackers]) => ({ app, trackers, connections: 1, categories: {} })), plaintext: {} });

describe('privacy page', () => {
  it('builds a series per application with zeros where it was not seen', () => {
    const trends = appTrends([rec([['a.exe', 3]]), rec([['b.exe', 5]]), rec([['a.exe', 1], ['b.exe', 2]])]);
    expect(trends.find((x) => x.app === 'a.exe')?.series).toEqual([3, 0, 1]);
    expect(trends[0].app).toBe('b.exe');
  });
  it('escapes host names from the network', () => {
    const html = privacyHtml([{ kind: 'http', host: '<script>', method: 'GET', target: '/', isForm: false, hasCredentialsHeader: false, app: '', time: 0, connection: null, packet: 4 }], []);
    expect(html).not.toContain('<script>');
    expect(html).toContain('data-packet="4"');
  });
});
