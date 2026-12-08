// Pure helpers for the Analyses tab and the follow-stream dialog (stage 8). No DOM.
import type { WaterfallPhase } from './analysisTypes';

/** Base64 (as the server sends payload bytes) → bytes. */
export function decodeBase64(text: string): Uint8Array {
  const binary = atob(text);
  const out = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) out[i] = binary.charCodeAt(i);
  return out;
}

/** Printable ASCII; line breaks kept; everything else shown as a dot (like Wireshark's ASCII view). */
export function asciiView(bytes: Uint8Array): string {
  let out = '';
  for (const b of bytes) out += b === 10 || b === 13 || b === 9 ? String.fromCharCode(b) : b >= 32 && b < 127 ? String.fromCharCode(b) : '.';
  return out;
}

/** "00000000  47 45 54 20 …  GET " — 16 bytes per line. */
export function hexDump(bytes: Uint8Array): string {
  const lines: string[] = [];
  for (let i = 0; i < bytes.length; i += 16) {
    const row = bytes.subarray(i, i + 16);
    const hex = [...row].map((b) => b.toString(16).padStart(2, '0')).join(' ').padEnd(47, ' ');
    const text = [...row].map((b) => (b >= 32 && b < 127 ? String.fromCharCode(b) : '.')).join('');
    lines.push(`${i.toString(16).padStart(8, '0')}  ${hex}  ${text}`);
  }
  return lines.join('\n');
}

/** UTF-8 view; invalid sequences become the replacement character. */
export function utf8View(bytes: Uint8Array): string {
  return new TextDecoder('utf-8', { fatal: false }).decode(bytes);
}

/** Start (Unix ms) of "the last N minutes" relative to the end of the capture; undefined = everything. */
export function rangeStart(endMs: number, minutes: number): number | undefined {
  return minutes > 0 ? endMs - minutes * 60_000 : undefined;
}

export interface BarSpan { left: number; width: number }

/** Phase → percentage position inside a bar of `totalMs` (a minimum width keeps tiny phases visible). */
export function phaseSpan(phase: WaterfallPhase, totalMs: number): BarSpan {
  if (totalMs <= 0) return { left: 0, width: 100 };
  const left = Math.min(100, (phase.startMs / totalMs) * 100);
  const width = Math.min(100 - left, Math.max(0.6, (phase.durationMs / totalMs) * 100));
  return { left, width };
}

/** 0-100 → "good" … "poor" colour name used by CSS (`q-good`). */
export function qualityClass(score: number | null): string {
  if (score === null) return 'q-unknown';
  return score >= 85 ? 'q-excellent' : score >= 70 ? 'q-good' : score >= 50 ? 'q-fair' : 'q-poor';
}

/** Delta between two values as "+12 %" / "−40 %" / "new" / "gone". */
export function changeLabel(a: number, b: number): string {
  if (a === 0 && b === 0) return '0';
  if (a === 0) return '+';
  if (b === 0) return '−100 %';
  const pct = Math.round(((b - a) / a) * 100);
  return `${pct > 0 ? '+' : pct < 0 ? '−' : ''}${Math.abs(pct)} %`;
}

/** Reads a saved summary file; throws when it does not look like one. */
export function parseSummary(text: string): import('./analysisTypes').CaptureSummary {
  const value = JSON.parse(text) as Record<string, unknown>;
  if (typeof value !== 'object' || value === null || typeof value.bytes !== 'number' || typeof value.apps !== 'object') throw new Error('not a summary');
  return value as unknown as import('./analysisTypes').CaptureSummary;
}
