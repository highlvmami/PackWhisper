// Packet comparison: the fields of two packets side by side, differences first.
import type { PacketDetail, ProtocolField } from './types';

export interface DiffRow { layer: string; key: string; a: string | null; b: string | null; same: boolean }
export interface PacketDiff {
  rows: DiffRow[];
  differing: number;
  /** Byte positions that differ (within the shorter packet), capped for display. */
  bytesDiffering: number;
  lengthA: number;
  lengthB: number;
}

function flatten(fields: readonly ProtocolField[], out: [string, string][], counts: Map<string, number>): void {
  for (const f of fields) {
    const seen = (counts.get(f.key) ?? 0) + 1;
    counts.set(f.key, seen);
    out.push([seen > 1 ? `${f.key}#${seen}` : f.key, f.value]);
    if (f.children?.length) flatten(f.children, out, counts);
  }
}

function layerFields(p: PacketDetail): Map<string, Map<string, string>> {
  const result = new Map<string, Map<string, string>>();
  const layerCounts = new Map<string, number>();
  for (const layer of p.layers) {
    const n = (layerCounts.get(layer.protocolId) ?? 0) + 1;
    layerCounts.set(layer.protocolId, n);
    const flat: [string, string][] = [];
    flatten(layer.fields, flat, new Map());
    result.set(n > 1 ? `${layer.protocolId}#${n}` : layer.protocolId, new Map(flat));
  }

  return result;
}

function bytesOf(p: PacketDetail): Uint8Array {
  const text = atob(p.bytesBase64);
  const bytes = new Uint8Array(text.length);
  for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i);
  return bytes;
}

export function diffPackets(a: PacketDetail, b: PacketDetail): PacketDiff {
  const fa = layerFields(a), fb = layerFields(b);
  const layers = [...new Set([...fa.keys(), ...fb.keys()])];
  const rows: DiffRow[] = [];
  for (const layer of layers) {
    const ma = fa.get(layer), mb = fb.get(layer);
    const keys = [...new Set([...(ma?.keys() ?? []), ...(mb?.keys() ?? [])])];
    for (const key of keys) {
      const va = ma?.get(key) ?? null, vb = mb?.get(key) ?? null;
      rows.push({ layer, key, a: va, b: vb, same: va === vb });
    }
  }

  const ba = bytesOf(a), bb = bytesOf(b);
  let bytesDiffering = 0;
  for (let i = 0; i < Math.min(ba.length, bb.length); i++) if (ba[i] !== bb[i]) bytesDiffering++;
  return { rows, differing: rows.filter((r) => !r.same).length, bytesDiffering, lengthA: ba.length, lengthB: bb.length };
}
