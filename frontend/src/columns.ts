// P10 — packet list columns. Built-in columns read the row itself; "field" columns show
// any protocol field (e.g. ip.ttl) and are filled from the server for the visible rows.
import { relativeTime } from './format';
import type { PacketRow } from './types';

export interface ColumnSetting {
  id: string;
  width?: number | null;
  field?: string | null;
  title?: string | null;
}

export const BUILTIN_COLUMNS = ['no', 'time', 'source', 'destination', 'protocol', 'length', 'info', 'srcPort', 'dstPort', 'domain', 'app', 'absTime'] as const;
export type BuiltinColumn = (typeof BUILTIN_COLUMNS)[number];

export const DEFAULT_COLUMNS: readonly ColumnSetting[] = [
  { id: 'no', width: 70 },
  { id: 'time', width: 100 },
  { id: 'source', width: 150 },
  { id: 'destination', width: 170 },
  { id: 'protocol', width: 80 },
  { id: 'length', width: 70 },
  { id: 'info' },
];

/** Default widths in px; "info" (and any column without a width) takes the remaining space. */
const DEFAULT_WIDTH: Partial<Record<BuiltinColumn, number>> = {
  no: 70, time: 100, source: 150, destination: 170, protocol: 80, length: 70, srcPort: 80, dstPort: 80, domain: 180, app: 120, absTime: 120,
};

export function isField(c: ColumnSetting): boolean {
  return c.id === 'field' && !!c.field;
}

/** Unique key of a column (field columns are told apart by their field). */
export function columnKey(c: ColumnSetting): string {
  return isField(c) ? `field:${c.field}` : c.id;
}

/** CSS grid template for the columns: fixed widths, flexible ones share the rest. */
export function gridTemplate(columns: readonly ColumnSetting[]): string {
  return columns
    .map((c) => {
      const width = c.width ?? (isField(c) ? 110 : DEFAULT_WIDTH[c.id as BuiltinColumn]);
      return c.id === 'info' && !c.width ? 'minmax(200px, 1fr)' : `${width ?? 120}px`;
    })
    .join(' ');
}

export interface CellContext {
  firstTime: number;
  /** Time reference (Wireshark: Ctrl+T): the Time column counts from this packet instead of the first one. */
  timeRef?: number | null;
  app: (row: PacketRow) => string | null;
  field: (row: PacketRow, key: string) => string | undefined;
}

/** Plain-text value of a cell (escaped by the caller). */
export function cellText(c: ColumnSetting, row: PacketRow, ctx: CellContext): string {
  switch (c.id) {
    case 'no': return String(row.n);
    case 'time': return relativeTime(row.t, ctx.timeRef ?? ctx.firstTime);
    case 'absTime': return new Date(row.t).toLocaleTimeString(undefined, { hour12: false }) + `.${String(Math.floor(row.t % 1000)).padStart(3, '0')}`;
    case 'source': return row.src;
    case 'destination': return row.dst;
    case 'protocol': return row.proto;
    case 'length': return String(row.len);
    case 'info': return row.info;
    case 'srcPort': return row.srcPort?.toString() ?? '';
    case 'dstPort': return row.dstPort?.toString() ?? '';
    case 'domain': return row.domain ?? '';
    case 'app': return ctx.app(row) ?? '';
    case 'field': return c.field ? ctx.field(row, c.field) ?? '…' : '';
    default: return '';
  }
}

/** Moves the column at `from` to `to` (drag or ↑/↓ in the editor). */
export function moveColumn<T>(columns: readonly T[], from: number, to: number): T[] {
  const next = [...columns];
  if (from < 0 || from >= next.length) return next;
  const [item] = next.splice(from, 1);
  next.splice(Math.max(0, Math.min(next.length, to)), 0, item);
  return next;
}
