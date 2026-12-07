// C3/C8 — data for the TCP time/sequence graph (tcptrace style) and the sliding window view,
// derived from NetEvents of one connection. Pure functions, no DOM.
//
// Theory (Kurose & Ross §3.5): the sender numbers bytes; the receiver's cumulative ACK says
// "I have everything below this number" and its window says how much more it will accept.
// Bytes between the ACK and the highest sent byte are "in flight"; the sender may keep sending
// until it has `window` bytes outstanding (flow control; congestion control limits it further).
import type { NetEventDto } from './types';

export interface TraceSegment {
  t: number;
  /** Relative sequence number of the first byte. */
  seq: number;
  len: number;
  retransmission: boolean;
}

export interface TraceAck {
  t: number;
  /** Relative cumulative ACK: next byte the receiver expects. */
  ack: number;
  /** Advertised receive window in bytes, *without* window scaling (see `windowScaleKnown`). */
  window: number;
  duplicate: boolean;
}

export interface SackBlock {
  /** Time of the ACK that carried the block. */
  t: number;
  from: number;
  to: number;
}

export interface TcpTrace {
  /** True when the client sends most of the data (uploads); otherwise the server does (downloads). */
  dataFromClient: boolean;
  segments: TraceSegment[];
  acks: TraceAck[];
  /** Typical payload size, the unit of the sliding window picture. */
  mss: number;
  /** Raw sequence number of relative 0 on the data side (to convert SACK blocks). */
  rawBase: number | null;
}

const RETRANSMISSIONS = new Set(['TcpRetransmission', 'TcpFastRetransmission']);

/** Builds the trace of the busier direction. Returns null when the connection has no TCP data. */
export function buildTrace(events: readonly NetEventDto[]): TcpTrace | null {
  const tcp = events.filter((e) => e.details && 'rawSeq' in e.details && e.details.relativeSeq != null);
  let fromClientBytes = 0;
  let fromServerBytes = 0;
  for (const e of tcp) {
    const d = e.details!;
    if ((d.payloadLength ?? 0) <= 0) continue;
    if (d.fromClient) fromClientBytes += d.payloadLength!;
    else fromServerBytes += d.payloadLength!;
  }
  if (fromClientBytes === 0 && fromServerBytes === 0) return null;
  const dataFromClient = fromClientBytes >= fromServerBytes;

  const segments: TraceSegment[] = [];
  const acks: TraceAck[] = [];
  const sizes = new Map<number, number>();
  let rawBase: number | null = null;
  for (const e of tcp) {
    const d = e.details!;
    if (d.fromClient === dataFromClient && (d.payloadLength ?? 0) > 0) {
      segments.push({ t: e.t, seq: d.relativeSeq!, len: d.payloadLength!, retransmission: RETRANSMISSIONS.has(e.kind) });
      sizes.set(d.payloadLength!, (sizes.get(d.payloadLength!) ?? 0) + 1);
      if (rawBase === null && d.rawSeq != null) rawBase = (d.rawSeq - d.relativeSeq!) >>> 0;
    } else if (d.fromClient !== dataFromClient && d.relativeAck != null && d.flags?.includes('ACK')) {
      acks.push({ t: e.t, ack: d.relativeAck, window: d.window ?? 0, duplicate: e.kind === 'TcpDuplicateAck' });
    }
  }
  if (segments.length === 0) return null;
  // The most common size is the MSS in practice; the last, smaller segment of a burst is not.
  const mss = [...sizes.entries()].sort((a, b) => b[1] - a[1] || b[0] - a[0])[0][0];
  return { dataFromClient, segments, acks, mss, rawBase };
}

/** "SACK 100-200, 300-400" (raw sequence numbers, as the TCP dissector prints them). */
export function parseSack(value: string): [number, number][] {
  const out: [number, number][] = [];
  for (const m of value.matchAll(/(\d+)-(\d+)/g)) out.push([Number(m[1]), Number(m[2])]);
  return out;
}

/** Converts raw sequence numbers to relative ones, handling 32-bit wrap-around. */
export function toRelative(raw: number, rawBase: number): number {
  return (raw - rawBase) >>> 0;
}

/** SACK blocks of the receiver's ACKs, relative to the data stream (C3: "SACK blokları işaretli"). */
export function sackBlocks(items: readonly { t: number; value: string }[], rawBase: number): SackBlock[] {
  const blocks: SackBlock[] = [];
  for (const item of items) {
    for (const [from, to] of parseSack(item.value)) {
      const f = toRelative(from, rawBase);
      const e = toRelative(to, rawBase);
      // Blocks far away from the stream (a bogus base after a mid-stream start) are dropped.
      if (e > f && e - f < 0x4000_0000) blocks.push({ t: item.t, from: f, to: e });
    }
  }
  return blocks;
}

// ---------- C8: sliding window ----------

export interface WindowState {
  t: number;
  /** Everything below this has been acknowledged. */
  acked: number;
  /** Highest byte sent so far (exclusive). */
  sent: number;
  /** The sender may send up to here (acked + window). */
  limit: number;
  window: number;
  mss: number;
}

/** State of the sliding window at time `t` (an estimate: window scaling is not applied). */
export function windowAt(trace: TcpTrace, t: number): WindowState {
  let acked = 0;
  let sent = 0;
  let window = 0;
  for (const s of trace.segments) {
    if (s.t > t) break;
    sent = Math.max(sent, s.seq + s.len);
  }
  for (const a of trace.acks) {
    if (a.t > t) break;
    acked = Math.max(acked, a.ack);
    window = a.window;
  }
  acked = Math.min(acked, sent);
  return { t, acked, sent, limit: acked + window, window, mss: trace.mss };
}

export type CellKind = 'acked' | 'inflight' | 'sendable' | 'outside';
export interface WindowCell {
  /** Sequence number of the cell's first byte. */
  seq: number;
  kind: CellKind;
}

/**
 * Segment-sized cells around the window: a few acknowledged ones before it, then in flight,
 * sendable (inside the window, not yet sent) and outside the window.
 */
export function windowCells(state: WindowState, count = 24, contextBefore = 3): WindowCell[] {
  const mss = Math.max(1, state.mss);
  const first = Math.max(0, Math.floor(state.acked / mss) - contextBefore);
  const cells: WindowCell[] = [];
  for (let i = 0; i < count; i++) {
    const seq = (first + i) * mss;
    const end = seq + mss;
    const kind: CellKind = end <= state.acked ? 'acked'
      : seq < state.sent ? 'inflight'
      : seq < state.limit ? 'sendable'
      : 'outside';
    cells.push({ seq, kind });
  }
  return cells;
}

// ---------- C4: throughput helpers ----------

export interface ThroughputData {
  startMs: number;
  bucketMs: number;
  outbound: number[];
  inbound: number[];
  apps: { name: string; bytes: number[] }[];
}

/** Bytes per bucket → bits per second. */
export function bitsPerSecond(bytes: number, bucketMs: number): number {
  return (bytes * 8 * 1000) / bucketMs;
}

/** 1.2 Mbit/s, 340 kbit/s … */
export function formatRate(bitsPerSec: number): string {
  if (bitsPerSec >= 1e9) return `${(bitsPerSec / 1e9).toFixed(1)} Gbit/s`;
  if (bitsPerSec >= 1e6) return `${(bitsPerSec / 1e6).toFixed(1)} Mbit/s`;
  if (bitsPerSec >= 1e3) return `${(bitsPerSec / 1e3).toFixed(0)} kbit/s`;
  return `${Math.round(bitsPerSec)} bit/s`;
}
