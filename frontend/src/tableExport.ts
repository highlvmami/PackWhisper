// Statistics tables as CSV or JSON (P7 follow-up). Pure functions so they can be tested.
export type Cell = string | number | boolean | null | undefined;
export type Row = Record<string, Cell>;

/** CSV with a byte-order mark (Excel then reads Turkish characters correctly). Cells that a spreadsheet could read as a formula get a leading apostrophe. */
export function toCsv(rows: readonly Row[], columns?: readonly string[]): string {
  const cols = columns ?? (rows.length ? Object.keys(rows[0]) : []);
  const cell = (v: Cell): string => {
    let text = v === null || v === undefined ? '' : String(v);
    if (/^[=+\-@\t\r]/.test(text) && typeof v === 'string') text = `'${text}`;
    return /[",;\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
  };
  return `﻿${[cols.join(','), ...rows.map((r) => cols.map((c) => cell(r[c])).join(','))].join('\r\n')}\r\n`;
}

export function toJson(rows: readonly Row[]): string {
  return JSON.stringify(rows, null, 2);
}

/** Stable sort by one column: numbers numerically, everything else as text. */
export function sortRows<T extends Row>(rows: readonly T[], key: string, descending: boolean): T[] {
  const dir = descending ? -1 : 1;
  return [...rows].sort((a, b) => {
    const x = a[key], y = b[key];
    if (typeof x === 'number' && typeof y === 'number') return (x - y) * dir;
    return String(x ?? '').localeCompare(String(y ?? ''), undefined, { numeric: true }) * dir;
  });
}

/** The packet list as a table (item 22). Only what the list shows; payload bytes are never part of it. */
export function packetRowsToTable(rows: readonly { n: number; t: number; src: string; dst: string; proto: string; len: number; info: string; srcPort?: number | null; dstPort?: number | null; flags?: string[] | null }[]): Row[] {
  return rows.map((r) => ({
    no: r.n, time: new Date(r.t).toISOString(), source: r.src, sourcePort: r.srcPort ?? null, destination: r.dst, destinationPort: r.dstPort ?? null,
    protocol: r.proto, length: r.len, flags: r.flags?.join(' ') ?? '', info: r.info,
  }));
}
