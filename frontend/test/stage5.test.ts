import { describe, expect, it } from 'vitest';
import { BookmarkSet, toRanges } from '../src/bookmarks';
import { parseFilter, rowTarget, connectionTarget } from '../src/filter';
import { matchShortcut } from '../src/shortcuts';
import { fileNameFrom } from '../src/api';
import type { Bookmark, ConnectionInfo, PacketRow } from '../src/types';

const bm = (kind: Bookmark['kind'], target: string, createdAt = 0): Bookmark =>
  ({ id: `${kind}-${target}`, kind, target, note: '', createdAt, updatedAt: createdAt });

describe('toRanges (A3 filtered export)', () => {
  it('merges consecutive numbers and drops duplicates', () => {
    expect(toRanges([5, 1, 2, 3, 3, 9, 10])).toEqual([[1, 3], [5, 5], [9, 10]]);
    expect(toRanges([])).toEqual([]);
  });
});

describe('BookmarkSet (G4)', () => {
  it('orders packets by number, then connections, and notifies', () => {
    const set = new BookmarkSet();
    let changes = 0;
    set.onChange(() => changes++);
    set.replace([bm('connection', 'tcp:x', 5), bm('packet', '20'), bm('packet', '3')]);
    expect(set.list().map((b) => b.target)).toEqual(['3', '20', 'tcp:x']);
    expect(set.has('packet', 3)).toBe(true);
    expect(set.packetNumbers()).toEqual(new Set([3, 20]));
    set.remove('packet-3');
    expect(set.size).toBe(2);
    expect(changes).toBe(2);
  });
});

const row: PacketRow = { n: 7, t: 0, src: '192.168.1.20', dst: '93.184.216.34', proto: 'TLS', len: 100, info: '', srcPort: 50000, dstPort: 443, flags: ['ACK'] };

describe('display filter with stage 5 context', () => {
  it('matches bookmarked rows and the app of their connection', () => {
    const bookmark = parseFilter('bookmark');
    const app = parseFilter('app:chrome and tls');
    if (!bookmark.ok || !app.ok) throw new Error('parse');
    expect(bookmark.test(rowTarget(row, { bookmarked: true }))).toBe(true);
    expect(bookmark.test(rowTarget(row))).toBe(false);
    expect(app.test(rowTarget(row, { app: 'Chrome' }))).toBe(true);
    expect(app.test(rowTarget(row, { app: null }))).toBe(false);
  });

  it('marks bookmarked connections', () => {
    const c = { key: 'k', transport: 'tcp', client: { address: '1.1.1.1', port: 1 }, server: { address: '2.2.2.2', port: 443 }, protocols: [] } as unknown as ConnectionInfo;
    const f = parseFilter('!bookmark');
    if (!f.ok) throw new Error('parse');
    expect(f.test(connectionTarget(c, true))).toBe(false);
    expect(f.test(connectionTarget(c))).toBe(true);
  });
});

describe('stage 5 shortcuts', () => {
  const key = (k: string, ctrl = false) => ({ key: k, ctrlKey: ctrl, metaKey: false, shiftKey: false, altKey: false });
  it('B bookmarks, Ctrl+S saves', () => {
    expect(matchShortcut(key('b'), false)).toBe('bookmark');
    expect(matchShortcut(key('b'), true)).toBeNull(); // typing a "b" in a field
    expect(matchShortcut(key('s', true), true)).toBe('save');
  });
});

describe('download file names', () => {
  it('reads plain and RFC 5987 names', () => {
    expect(fileNameFrom('attachment; filename=cap.pcapng; filename*=UTF-8\'\'cap%C4%B1.pcapng')).toBe('capı.pcapng');
    expect(fileNameFrom('attachment; filename="a b.pwsession"')).toBe('a b.pwsession');
    expect(fileNameFrom(null)).toBeNull();
  });
});
