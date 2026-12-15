// Small helpers shared by the D3 views (C3–C8): theme colours, sizing, axis styling.
import type { Axis } from 'd3-axis';
import type { Selection } from 'd3-selection';

/** Reads a CSS variable of the current theme (charts draw literal colours so exports match). */
export function css(name: string, fallback = '#888'): string {
  return getComputedStyle(document.documentElement).getPropertyValue(name).trim() || fallback;
}

export interface Theme {
  text: string;
  muted: string;
  border: string;
  bg: string;
  panel: string;
  accent: string;
  handshake: string;
  data: string;
  ack: string;
  retrans: string;
  rst: string;
  fin: string;
  dns: string;
  tls: string;
}

export function theme(): Theme {
  return {
    text: css('--text', '#e5e9f2'),
    muted: css('--muted', '#8a96b0'),
    border: css('--border', '#26324d'),
    bg: css('--bg', '#0b1020'),
    panel: css('--panel', '#121a2e'),
    accent: css('--accent', '#38bdf8'),
    handshake: css('--c-handshake', '#3b82f6'),
    data: css('--c-data', '#64748b'),
    ack: css('--c-ack', '#22c55e'),
    retrans: css('--c-retrans', '#f97316'),
    rst: css('--c-rst', '#ef4444'),
    fin: css('--c-fin', '#a855f7'),
    dns: css('--c-dns', '#eab308'),
    tls: css('--c-tls', '#06b6d4'),
  };
}

/** Categorical colours for applications / protocols: distinct on both themes. */
const STANDARD_SERIES = ['#38bdf8', '#22c55e', '#f59e0b', '#a855f7', '#ec4899', '#14b8a6', '#f97316', '#84cc16', '#6366f1', '#ef4444'];
/** Okabe-Ito based set: stays distinguishable for deuteranopia, protanopia and tritanopia. */
const COLOR_BLIND_SERIES = ['#56b4e9', '#e69f00', '#2fc79a', '#f0e442', '#4b8fe0', '#d55e00', '#cc79a7', '#a0a8b8', '#9bd8f5', '#aa4499'];

/** Mutated in place by {@link setPalette}, so every importer sees the current colours. */
export const SERIES_COLORS: string[] = [...STANDARD_SERIES];

export type PaletteName = 'standard' | 'colorBlind';

export function setPalette(name: PaletteName): void {
  SERIES_COLORS.splice(0, SERIES_COLORS.length, ...(name === 'colorBlind' ? COLOR_BLIND_SERIES : STANDARD_SERIES));
}

export function seriesColor(index: number): string {
  return SERIES_COLORS[index % SERIES_COLORS.length];
}

/** Colours the ticks/lines of a D3 axis with the theme so the exported SVG needs no CSS. */
export function styleAxis(selection: Selection<SVGGElement, unknown, null, undefined>, th: Theme): void {
  selection.selectAll('path, line').attr('stroke', th.border);
  selection.selectAll('text').attr('fill', th.muted).attr('font-size', 11).attr('font-family', 'Segoe UI, system-ui, sans-serif');
}

export type AnyAxis = Axis<number | { valueOf(): number }>;

export const NS = 'http://www.w3.org/2000/svg';

/** Width/height of a host element with sensible minimums (it is 0 while its tab is hidden). */
export function sizeOf(host: HTMLElement, minW = 360, minH = 240): { width: number; height: number } {
  return { width: Math.max(minW, host.clientWidth), height: Math.max(minH, host.clientHeight) };
}

/** Seconds with millisecond precision below a second: 0.012 s, 1.5 s, 2 min. */
export function formatSeconds(seconds: number): string {
  if (seconds < 1) return `${seconds.toFixed(3)} s`;
  if (seconds < 60) return `${seconds.toFixed(seconds < 10 ? 2 : 1)} s`;
  const m = Math.floor(seconds / 60);
  return `${m} dk ${Math.round(seconds - m * 60)} s`;
}
