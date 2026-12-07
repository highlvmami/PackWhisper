// G4 — bookmarks and notes of the current session, kept in sync with the server.
// Pure bookkeeping so it can be unit tested; the panel lives in views/bookmarkPanel.ts.
import type { Bookmark } from './types';

export type BookmarkKind = Bookmark['kind'];

export class BookmarkSet {
  private readonly byTarget = new Map<string, Bookmark>();
  private listeners: (() => void)[] = [];

  static key(kind: BookmarkKind, target: string): string {
    return `${kind}:${target}`;
  }

  onChange(listener: () => void): void {
    this.listeners.push(listener);
  }

  replace(items: readonly Bookmark[]): void {
    this.byTarget.clear();
    for (const b of items) this.byTarget.set(BookmarkSet.key(b.kind, b.target), b);
    this.emit();
  }

  upsert(b: Bookmark): void {
    this.byTarget.set(BookmarkSet.key(b.kind, b.target), b);
    this.emit();
  }

  remove(id: string): void {
    for (const [key, b] of this.byTarget) if (b.id === id) this.byTarget.delete(key);
    this.emit();
  }

  get(kind: BookmarkKind, target: string | number): Bookmark | undefined {
    return this.byTarget.get(BookmarkSet.key(kind, String(target)));
  }

  has(kind: BookmarkKind, target: string | number): boolean {
    return this.byTarget.has(BookmarkSet.key(kind, String(target)));
  }

  get size(): number {
    return this.byTarget.size;
  }

  /** Packets first (by number), then connections (by creation time). */
  list(): Bookmark[] {
    return [...this.byTarget.values()].sort((a, b) =>
      a.kind !== b.kind ? (a.kind === 'packet' ? -1 : 1)
      : a.kind === 'packet' ? Number(a.target) - Number(b.target)
      : a.createdAt - b.createdAt);
  }

  packetNumbers(): Set<number> {
    return new Set(this.list().filter((b) => b.kind === 'packet').map((b) => Number(b.target)));
  }

  connectionKeys(): Set<string> {
    return new Set(this.list().filter((b) => b.kind === 'connection').map((b) => b.target));
  }

  private emit(): void {
    for (const l of this.listeners) l();
  }
}

/**
 * Turns packet numbers into inclusive [from, to] ranges for the export request (A3):
 * "packets matching the display filter" can be thousands of numbers, mostly consecutive.
 */
export function toRanges(numbers: Iterable<number>): [number, number][] {
  const sorted = [...new Set(numbers)].filter((n) => Number.isFinite(n)).sort((a, b) => a - b);
  const ranges: [number, number][] = [];
  for (const n of sorted) {
    const last = ranges[ranges.length - 1];
    if (last && n === last[1] + 1) last[1] = n;
    else ranges.push([n, n]);
  }
  return ranges;
}
