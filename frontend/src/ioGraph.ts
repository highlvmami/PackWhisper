// Item 18: packets or bytes per time bucket for up to four display filters, drawn side by side.
import { parseFilter, rowTarget } from './filter';
import type { PacketRow } from './types';

export interface IoSeries { filter: string; error: string | null; packets: number[]; bytes: number[] }
export interface IoGraph { startMs: number; bucketMs: number; series: IoSeries[] }

export const IO_MAX_SERIES = 4;

/** Counts the rows that match each filter (an empty filter matches everything) in `buckets` equal slices of the capture. */
export function buildIoGraph(rows: readonly PacketRow[], filters: readonly string[], buckets = 60): IoGraph {
  const list = filters.slice(0, IO_MAX_SERIES);
  if (rows.length === 0) return { startMs: 0, bucketMs: 1, series: list.map((f) => ({ filter: f, error: null, packets: [], bytes: [] })) };
  let min = Infinity, max = -Infinity;
  for (const r of rows) { if (r.t < min) min = r.t; if (r.t > max) max = r.t; }
  const bucketMs = Math.max(1, (max - min) / buckets);
  const series = list.map((filter): IoSeries => {
    const parsed = parseFilter(filter);
    const s: IoSeries = { filter, error: parsed.ok ? null : parsed.error, packets: new Array(buckets).fill(0), bytes: new Array(buckets).fill(0) };
    if (!parsed.ok) return s;
    for (const r of rows) {
      if (!parsed.empty && !parsed.test(rowTarget(r))) continue;
      const i = Math.min(buckets - 1, Math.floor((r.t - min) / bucketMs));
      s.packets[i]++;
      s.bytes[i] += r.len;
    }
    return s;
  });
  return { startMs: min, bucketMs, series };
}
