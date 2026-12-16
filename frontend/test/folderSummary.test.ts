import { describe, expect, it } from 'vitest';
import { folderRows, folderTotals, type FolderResult } from '../src/folderSummary';
import type { CaptureSummary } from '../src/analysisTypes';

const summary = (packets: number): CaptureSummary => ({
  label: 'x', durationSeconds: 12.34, packets, connections: 3, bytes: packets * 100,
  apps: { a: 1, b: 9 }, countries: {}, protocols: { TCP: 5, DNS: 2 }, domains: {},
  avgRttMs: 20, retransmissionPercent: 1.5, quality: 80,
});

const result: FolderResult = {
  folder: 'C:\\caps', truncated: false,
  files: [
    { name: 'a.pcap', sizeBytes: 1000, summary: summary(10), error: null },
    { name: 'bad.pcap', sizeBytes: 5, summary: null, error: 'corrupt' },
  ],
};

describe('folderSummary', () => {
  it('builds one row per file', () => {
    const rows = folderRows(result);
    expect(rows).toHaveLength(2);
    expect(rows[0]).toMatchObject({ file: 'a.pcap', durationSeconds: 12.3, packets: 10, topApp: 'b', topProtocol: 'TCP', error: null });
    expect(rows[1]).toMatchObject({ file: 'bad.pcap', packets: null, error: 'corrupt' });
  });

  it('totals only the readable files', () => {
    expect(folderTotals(result)).toEqual({ files: 2, failed: 1, packets: 10, bytes: 1000 });
  });
});
