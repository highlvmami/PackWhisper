import { describe, expect, it } from 'vitest';
import { buildIoGraph } from '../src/ioGraph';
import type { PacketRow } from '../src/types';

const row = (n: number, t: number, proto: string, len: number): PacketRow => ({ n, t, src: '10.0.0.1', dst: '10.0.0.2', proto, len, info: '' });

describe('IO graph', () => {
  const rows = [row(1, 0, 'DNS', 100), row(2, 500, 'TCP', 200), row(3, 1000, 'DNS', 50)];
  it('counts everything for an empty filter and only matches for a filter', () => {
    const g = buildIoGraph(rows, ['', 'dns'], 2);
    expect(g.series[0].packets.reduce((a, b) => a + b, 0)).toBe(3);
    expect(g.series[1].packets).toEqual([1, 1]);
    expect(g.series[1].bytes).toEqual([100, 50]);
  });
  it('reports a broken filter instead of throwing', () => {
    expect(buildIoGraph(rows, ['((('], 2).series[0].error).not.toBeNull();
  });
});
