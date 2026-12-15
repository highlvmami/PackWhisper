// Pure formatting helpers (unit-tested in test/format.test.ts).
import { language, locale } from './i18n';

export function formatBytes(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`;
}

export function formatNumber(value: number, digits = 0): string {
  return value.toLocaleString(locale(), {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  });
}

/** Seconds since the first packet, Wireshark style: 0.000000, 1.234567 ... */
export function relativeTime(ms: number, firstMs: number): string {
  return ((ms - firstMs) / 1000).toFixed(6);
}

/** TCP flags as a compact badge text, e.g. ["SYN","ACK"] -> "SYN-ACK" for the classic handshake reply. */
export function flagBadge(flags: readonly string[] | null | undefined): string | null {
  if (!flags || flags.length === 0) return null;
  const set = new Set(flags);
  if (set.size === 2 && set.has('SYN') && set.has('ACK')) return 'SYN-ACK';
  if (set.size === 2 && set.has('FIN') && set.has('ACK')) return 'FIN-ACK';
  if (set.size === 2 && set.has('RST') && set.has('ACK')) return 'RST-ACK';
  return flags.join('-');
}

/** CSS class for a packet row, following the colour scheme of the spec (C1). */
export function rowClass(proto: string, flags: readonly string[] | null | undefined): string {
  if (flags?.includes('RST')) return 'row-rst';
  if (flags?.includes('SYN')) return 'row-handshake';
  if (flags?.includes('FIN')) return 'row-fin';
  switch (proto) {
    case 'TCP':
      return 'row-tcp';
    case 'UDP':
      return 'row-udp';
    case 'DNS':
      return 'row-dns';
    case 'TLS':
    case 'QUIC':
      return 'row-tls';
    case 'HTTP':
      return 'row-http';
    case 'IPv6':
    case 'IPv4':
      return 'row-ip';
    default:
      return 'row-other';
  }
}

export function escapeHtml(text: string): string {
  return text.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!);
}

/** 75 -> "1 dk 15 sn" / "1 min 15 s". */
export function formatDuration(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  const m = Math.floor(total / 60);
  const s = total % 60;
  const lang = language();
  const unit = lang === 'tr' ? { m: 'dk', s: 'sn' } : { m: 'min', s: 's' };
  if (m === 0) return `${s} ${unit.s}`;
  return `${m} ${unit.m} ${s} ${unit.s}`;
}

/** Translated analysis notes, e.g. ["tcp.dupAck#2"] → "[Yinelenen ACK #2] ". */
export function notesPrefix(notes: string[] | null | undefined, translate: (key: string) => string): string {
  if (!notes || notes.length === 0) return '';
  return notes
    .map((note) => {
      const [key, count] = note.split('#');
      return `[${translate(`analysis.${key}`)}${count ? ` #${count}` : ''}] `;
    })
    .join('');
}

/** Problems (retransmission, zero window …) get the warning row colour like Wireshark's black rows. */
export function hasProblem(notes: string[] | null | undefined): boolean {
  return !!notes?.some((n) => !n.startsWith('tcp.windowUpdate') && !n.startsWith('tcp.keepAlive'));
}
