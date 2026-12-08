// Pure helpers of the laboratory view (Stage 9), kept free of the DOM so they can be tested.
import type { ArqEvent, ArqPacket, ArqProtocol, ArqResult, LabKind, Scenario, TcpEvent, TcpParams, ArqParams } from './labTypes';

export interface Step {
  timeMs: number;
  key: string;
  args: Record<string, string>;
  important: boolean;
  /** Which engine produced it, when several run side by side (window and HTTP experiments); a lab.protocols key. */
  source?: string;
}

/** D7: events the step mode walks through. With `onlyImportant`, ordinary sends and ACKs are skipped. */
export function tcpSteps(events: readonly TcpEvent[], onlyImportant: boolean): Step[] {
  return events.filter((e) => !onlyImportant || e.important).map((e) => ({ timeMs: e.timeMs, key: e.key, args: e.args, important: e.important }));
}

/** D7: events of one or two ARQ runs merged by time (stable, so equal times keep the engine order). */
export function arqSteps(results: readonly ArqResult[], onlyImportant: boolean): Step[] {
  const all: Step[] = [];
  const two = results.length > 1;
  for (const r of results) {
    for (const e of r.events as readonly ArqEvent[]) {
      if (onlyImportant && !e.important) continue;
      all.push({ timeMs: e.timeMs, key: e.key, args: e.args, important: e.important, source: two ? r.protocol : undefined });
    }
  }
  return all.map((s, i) => ({ s, i })).sort((a, b) => a.s.timeMs - b.s.timeMs || a.i - b.i).map((x) => x.s);
}

export function clampStep(index: number, count: number): number {
  return count <= 0 ? 0 : Math.min(Math.max(0, Math.trunc(index)), count - 1);
}

/**
 * How much of a packet exists at time `t`: null when it has not been sent yet, otherwise how far it travelled
 * (0..1) and whether it is already gone (lost packets stop part-way).
 */
export function packetProgress(p: ArqPacket, t: number): { fraction: number; arrived: boolean; lost: boolean } | null {
  if (t < p.sentMs) return null;
  // A lost packet has no arrival time: it is drawn up to LOST_FRACTION of its way as soon as it is sent.
  if (p.arriveMs === null) return { fraction: LOST_FRACTION, arrived: false, lost: true };
  const span = p.arriveMs - p.sentMs;
  const fraction = span <= 0 ? 1 : Math.min(1, (t - p.sentMs) / span);
  return { fraction, arrived: fraction >= 1, lost: false };
}

/** A lost packet is drawn up to this part of its way. */
export const LOST_FRACTION = 0.6;

/** Linear scale from a domain to a pixel range. */
export function scale(d0: number, d1: number, r0: number, r1: number): (v: number) => number {
  const span = d1 - d0;
  return (v) => (span === 0 ? r0 : r0 + ((v - d0) / span) * (r1 - r0));
}

/** "Nice" axis ticks: about `count` values with round steps inside [0, max]. */
export function niceTicks(max: number, count = 5): number[] {
  if (!(max > 0)) return [0];
  const raw = max / count;
  const pow = 10 ** Math.floor(Math.log10(raw));
  const step = [1, 2, 5, 10].map((m) => m * pow).find((s) => s >= raw) ?? raw;
  const ticks: number[] = [];
  for (let v = 0; v <= max + step * 1e-9; v += step) ticks.push(Math.round(v / step) * step);
  return ticks;
}

export function formatMs(ms: number): string {
  return ms >= 10_000 ? `${(ms / 1000).toFixed(1)} s` : ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${ms.toFixed(ms < 10 ? 1 : 0)} ms`;
}

/** D6: the content of a `.pwscenario` file. The server checks and normalizes it again when it is opened. */
export function scenarioJson(s: Scenario): string {
  return JSON.stringify({ format: 'pwscenario', version: 1, kind: s.kind, name: s.name, algorithm: s.algorithm, tcp: s.tcp, arq: s.arq, routing: s.routing, nat: s.nat, switch: s.switch, mac: s.mac, dns: s.dns, http: s.http }, null, 2);
}

export function scenarioFileName(s: Pick<Scenario, 'kind' | 'name'>): string {
  const base = (s.name || s.kind).replace(/[^\p{L}\p{N}._-]+/gu, '_').replace(/^_+|_+$/g, '') || s.kind;
  return `${base}.pwscenario`;
}

/** The ARQ protocols an experiment shows. */
export function arqProtocols(kind: LabKind): ArqProtocol[] {
  return kind === 'saw' ? ['stopAndWait'] : kind === 'window' ? ['goBackN', 'selectiveRepeat'] : [];
}

export function isTcpKind(kind: LabKind): boolean {
  return kind === 'reno' || kind === 'race';
}

/** Experiments of laboratory II (K1-K6); they bring their own form and drawing. */
export const EXTRA_KINDS: readonly LabKind[] = ['routing', 'nat', 'switch', 'mac', 'dns', 'http'];
export const isExtraKind = (kind: LabKind): boolean => EXTRA_KINDS.includes(kind);

/** Loss rate is shown as a percentage in the form but sent as a fraction. */
export const toPercent = (fraction: number): number => Math.round(fraction * 10_000) / 100;
export const fromPercent = (percent: number): number => percent / 100;

export type ParamSpec = { key: string; min: number; max: number; step: number; percent?: boolean };

export const TCP_FIELDS: ParamSpec[] = [
  { key: 'segments', min: 1, max: 5000, step: 10 },
  { key: 'rttMs', min: 1, max: 2000, step: 10 },
  { key: 'lossRate', min: 0, max: 50, step: 0.1, percent: true },
  { key: 'bandwidthMbps', min: 0.1, max: 10000, step: 1 },
  { key: 'bufferPackets', min: 1, max: 5000, step: 5 },
  { key: 'initialSsthresh', min: 2, max: 10000, step: 1 },
  { key: 'initialCwnd', min: 1, max: 100, step: 1 },
  { key: 'rtoMs', min: 0, max: 60000, step: 50 },
  { key: 'seed', min: 0, max: Number.MAX_SAFE_INTEGER, step: 1 },
];

export const ARQ_FIELDS: ParamSpec[] = [
  { key: 'segments', min: 1, max: 500, step: 1 },
  { key: 'windowSize', min: 1, max: 64, step: 1 },
  { key: 'rttMs', min: 1, max: 5000, step: 10 },
  { key: 'txMs', min: 0.1, max: 1000, step: 1 },
  { key: 'lossRate', min: 0, max: 90, step: 1, percent: true },
  { key: 'timeoutMs', min: 0, max: 60000, step: 10 },
  { key: 'seed', min: 0, max: Number.MAX_SAFE_INTEGER, step: 1 },
];

/** Reads a number typed into a field, keeping it inside the limits; an empty or broken text keeps the old value. */
export function readField(text: string, spec: ParamSpec, previous: number): number {
  const n = Number(text.replace(',', '.'));
  if (text.trim() === '' || !Number.isFinite(n)) return previous;
  const clamped = Math.min(spec.max, Math.max(spec.min, n));
  return spec.percent ? fromPercent(clamped) : clamped;
}

export function defaultScenario(kind: LabKind, tcp: TcpParams, arq: ArqParams): Scenario {
  return { kind, name: '', algorithm: 'reno', tcp, arq };
}
