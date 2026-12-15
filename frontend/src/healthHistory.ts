import { t } from './i18n';
// Network health history: one point per finished live capture (round trip, retransmissions, quality).
export interface HealthRecord {
  at: string;
  durationSeconds: number;
  packets: number;
  bytes: number;
  avgRttMs: number | null;
  retransmissionPercent: number | null;
  quality: number | null;
}

/** Inline SVG line chart of one metric over the records (oldest left). Null values leave gaps. */
export function sparkline(values: readonly (number | null)[], width = 260, height = 56): string {
  const points = values.map((v, i) => ({ v, i })).filter((p): p is { v: number; i: number } => p.v !== null);
  if (points.length === 0) return '';
  const min = Math.min(...points.map((p) => p.v)), max = Math.max(...points.map((p) => p.v));
  const span = max - min || 1;
  const x = (i: number) => (values.length === 1 ? width / 2 : 4 + (i * (width - 8)) / (values.length - 1));
  const y = (v: number) => height - 6 - ((v - min) / span) * (height - 12);
  const path = points.map((p, k) => `${k === 0 || points[k - 1].i !== p.i - 1 ? 'M' : 'L'}${x(p.i).toFixed(1)} ${y(p.v).toFixed(1)}`).join(' ');
  const dots = points.map((p) => `<circle cx="${x(p.i).toFixed(1)}" cy="${y(p.v).toFixed(1)}" r="2.5" />`).join('');
  const label = t('a11y.sparkline', { last: String(Math.round(points[points.length - 1].v * 100) / 100), min: String(Math.round(min * 100) / 100), max: String(Math.round(max * 100) / 100), count: String(points.length) });
  return `<svg class="spark" viewBox="0 0 ${width} ${height}" width="${width}" height="${height}" role="img" aria-label="${label.replace(/"/g, '&quot;')}"><path d="${path}" fill="none" />${dots}</svg>`;
}

export function average(values: readonly (number | null)[]): number | null {
  const real = values.filter((v): v is number => v !== null);
  return real.length ? real.reduce((a, b) => a + b, 0) / real.length : null;
}
