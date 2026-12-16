// Folder of captures: one summary table (pure helpers, so they can be tested).
import type { CaptureSummary } from './analysisTypes';
import type { Row } from './tableExport';

export interface FolderFile { name: string; sizeBytes: number; summary: CaptureSummary | null; error: string | null }
export interface FolderResult { folder: string; files: FolderFile[]; truncated: boolean }

/** Table rows, one per file. Files that could not be read keep their name and the reason. */
export function folderRows(result: FolderResult): Row[] {
  return result.files.map((f) => {
    const s = f.summary;
    return {
      file: f.name,
      sizeBytes: f.sizeBytes,
      durationSeconds: s ? Math.round(s.durationSeconds * 10) / 10 : null,
      packets: s?.packets ?? null,
      connections: s?.connections ?? null,
      bytes: s?.bytes ?? null,
      avgRttMs: s?.avgRttMs ?? null,
      retransmissionPercent: s?.retransmissionPercent ?? null,
      quality: s?.quality ?? null,
      topApp: s ? topKey(s.apps) : null,
      topProtocol: s ? topKey(s.protocols) : null,
      error: f.error,
    };
  });
}

function topKey(map: Record<string, number>): string | null {
  let best: string | null = null;
  for (const [k, v] of Object.entries(map)) if (best === null || v > map[best]) best = k;
  return best;
}

/** Totals over the files that could be read. */
export function folderTotals(result: FolderResult): { files: number; failed: number; packets: number; bytes: number } {
  let packets = 0, bytes = 0, failed = 0;
  for (const f of result.files) {
    if (f.summary) { packets += f.summary.packets; bytes += f.summary.bytes; } else failed++;
  }
  return { files: result.files.length, failed, packets, bytes };
}
