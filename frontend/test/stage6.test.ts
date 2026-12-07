import { describe, expect, it } from 'vitest';
import { CommandRegistry, fold, fuzzyScore, rank, type Command } from '../src/commands';
import { compileRules, DEFAULT_RULES, safeColor } from '../src/coloring';
import { cellText, columnKey, DEFAULT_COLUMNS, gridTemplate, moveColumn } from '../src/columns';
import { clampLayout, DEFAULT_LAYOUT } from '../src/layout';
import { normalizeFieldKey } from '../src/views/columnDialog';
import { paletteItems } from '../src/views/commandPalette';
import { rowTarget } from '../src/filter';
import { matchShortcut } from '../src/shortcuts';
import { setLanguage } from '../src/i18n';
import type { PacketRow } from '../src/types';

const row = (over: Partial<PacketRow> = {}): PacketRow => ({
  n: 5, t: 1000, src: '10.0.0.1', dst: '10.0.0.2', proto: 'DNS', len: 80, info: 'query', srcPort: 5353, dstPort: 53, notes: [], ...over,
} as PacketRow);

describe('commands and palette (P12, P14)', () => {
  it('folds Turkish letters so "sifre" finds "şifreli"', () => {
    expect(fold('Şifreli İŞLEM ığ')).toBe('sifreli islem ig');
    expect(fuzzyScore('sifre', 'Şifreli')).toBeGreaterThanOrEqual(0);
    expect(fuzzyScore('xyz', 'Kaydet')).toBe(-1);
  });

  it('ranks word starts and shorter names higher', () => {
    const items = ['Oturumu kaydet', 'Kaydet', 'Tema'];
    expect(rank('kaydet', items, (x) => x).map((r) => r.item)).toEqual(['Kaydet', 'Oturumu kaydet']);
  });

  it('runs only enabled commands', () => {
    const calls: string[] = [];
    const registry = new CommandRegistry();
    registry.add({ id: 'a', label: 'x', run: () => calls.push('a') }, { id: 'b', label: 'x', run: () => calls.push('b'), enabled: () => false });
    expect(registry.run('a')).toBe(true);
    expect(registry.run('b')).toBe(false);
    expect(registry.run('missing')).toBe(false);
    expect(calls).toEqual(['a']);
  });

  it('palette offers a jump for "#12" and finds commands by keyword', () => {
    setLanguage('tr');
    const commands: Command[] = [
      { id: 'save', label: 'cmd.save', run: () => undefined, keywords: 'export dışa aktar' },
      { id: 'off', label: 'cmd.open', run: () => undefined, enabled: () => false },
    ];
    const source = { commands: () => commands, connections: () => [{ key: 'k', label: 'www.example.test', detail: '1.2.3.4' }], goToPacket: () => true, selectConnection: () => undefined };
    expect(paletteItems('#12', source)[0].kind).toBe('packet');
    expect(paletteItems('export', source).map((i) => i.kind)).toEqual(['command']);
    expect(paletteItems('example', source).some((i) => i.kind === 'connection')).toBe(true);
    expect(paletteItems('', source)).toHaveLength(1); // the disabled command is hidden
  });
});

describe('coloring rules (P9)', () => {
  it('the first enabled matching rule gives the colour', () => {
    const rules = compileRules([
      { name: 'off', filter: 'dns', color: '#111111', enabled: false },
      { name: 'dns', filter: 'dns', color: '#eab308', enabled: true },
      { name: 'any', filter: 'port:53', color: '#222222', enabled: true },
    ]);
    expect(rules.colorOf(rowTarget(row()))).toBe('#eab308');
    expect(rules.colorOf(rowTarget(row({ proto: 'TCP', dstPort: 80, srcPort: 1234 })))).toBeNull();
  });

  it('reports rules whose filter does not parse and skips them', () => {
    const rules = compileRules([{ name: 'bad', filter: 'port:', color: '#ffffff', enabled: true }, ...DEFAULT_RULES.slice(4, 5)]);
    expect(rules.invalid).toEqual(['bad']);
    expect(rules.colorOf(rowTarget(row()))).toBe('#eab308');
  });

  it('only accepts #rrggbb colours', () => {
    expect(safeColor('#AABBCC')).toBe('#aabbcc');
    expect(safeColor('red;background:url(x)')).toBeNull();
    expect(safeColor('#fff')).toBeNull();
  });
});

describe('columns (P10)', () => {
  it('builds a grid template and cell text', () => {
    expect(gridTemplate(DEFAULT_COLUMNS)).toBe('70px 100px 150px 170px 80px 70px minmax(200px, 1fr)');
    const ctx = { firstTime: 1000, app: () => 'chrome', field: (_r: PacketRow, k: string) => (k === 'ip.ttl' ? '64' : undefined) };
    expect(cellText({ id: 'no' }, row(), ctx)).toBe('5');
    expect(cellText({ id: 'app' }, row(), ctx)).toBe('chrome');
    expect(cellText({ id: 'field', field: 'ip.ttl' }, row(), ctx)).toBe('64');
    expect(cellText({ id: 'field', field: 'ip.id' }, row(), ctx)).toBe('…');
    expect(columnKey({ id: 'field', field: 'ip.ttl' })).toBe('field:ip.ttl');
  });

  it('moves columns without mutating the input', () => {
    const list = ['a', 'b', 'c'];
    expect(moveColumn(list, 0, 2)).toEqual(['b', 'c', 'a']);
    expect(moveColumn(list, 5, 0)).toEqual(list);
    expect(list).toEqual(['a', 'b', 'c']);
  });

  it('accepts only dotted protocol field names', () => {
    expect(normalizeFieldKey(' ip.ttl ')).toBe('ip.ttl');
    expect(normalizeFieldKey('tcp.window_size')).toBe('tcp.window_size');
    expect(normalizeFieldKey('ttl')).toBeNull();
    expect(normalizeFieldKey('ip.ttl; drop')).toBeNull();
  });
});

describe('layout (P15) and shortcuts (P14, P17)', () => {
  it('clamps panel widths and keeps defaults', () => {
    expect(clampLayout(null)).toEqual(DEFAULT_LAYOUT);
    expect(clampLayout({ leftWidth: 5, rightWidth: 99999, rightVisible: false })).toMatchObject({ leftWidth: 160, rightWidth: 900, rightVisible: false });
    expect(clampLayout({ leftWidth: Number.NaN }).leftWidth).toBe(160);
  });

  const key = (k: string, ctrl = false, shift = false) => ({ key: k, ctrlKey: ctrl, shiftKey: shift, altKey: false, metaKey: false });
  it('maps the new shortcuts', () => {
    expect(matchShortcut(key('k', true), true)).toBe('palette');
    expect(matchShortcut(key('P', true, true), false)).toBe('palette');
    expect(matchShortcut(key('b', true), false)).toBe('toggleLeft');
    expect(matchShortcut(key('B', true, true), false)).toBe('toggleRight');
    expect(matchShortcut(key('=', true), false)).toBe('uiZoomIn');
    expect(matchShortcut(key('+', true, true), false)).toBe('uiZoomIn');
    expect(matchShortcut(key('-', true), false)).toBe('uiZoomOut');
    expect(matchShortcut(key('0', true), false)).toBe('uiZoomReset');
    expect(matchShortcut(key('F10'), false)).toBe('menu');
  });
});
