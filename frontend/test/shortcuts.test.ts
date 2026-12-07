import { describe, expect, it } from 'vitest';
import { matchShortcut, SHORTCUTS } from '../src/shortcuts';
import { t, setLanguage } from '../src/i18n';

const key = (k: string, mods: Partial<{ ctrl: boolean; shift: boolean; alt: boolean; meta: boolean }> = {}) => ({
  key: k, ctrlKey: !!mods.ctrl, shiftKey: !!mods.shift, altKey: !!mods.alt, metaKey: !!mods.meta,
});

describe('keyboard shortcuts (G6)', () => {
  it('maps keys to actions', () => {
    expect(matchShortcut(key('e', { ctrl: true }), false)).toBe('captureToggle');
    expect(matchShortcut(key(' '), false)).toBe('playPause');
    expect(matchShortcut(key('ArrowRight'), false)).toBe('stepForward');
    expect(matchShortcut(key('?', { shift: true }), false)).toBe('help');
    expect(matchShortcut(key('/'), false)).toBe('focusFilter');
    expect(matchShortcut(key('3', { ctrl: true }), false)).toBe('tab3');
    expect(matchShortcut(key('L', { ctrl: true, shift: true }), false)).toBe('toggleTheme');
    expect(matchShortcut(key('e', { meta: true }), false)).toBe('captureToggle');
  });

  it('does not steal plain keys while typing', () => {
    expect(matchShortcut(key(' '), true)).toBeNull();
    expect(matchShortcut(key('/'), true)).toBeNull();
    expect(matchShortcut(key('?', { shift: true }), true)).toBeNull();
    expect(matchShortcut(key('f', { ctrl: true }), true)).toBe('focusFilter');
    expect(matchShortcut(key('Escape'), true)).toBe('clearFilter');
  });

  it('ignores Alt combinations and unknown keys', () => {
    expect(matchShortcut(key('e', { ctrl: true, alt: true }), false)).toBeNull();
    expect(matchShortcut(key('q'), false)).toBeNull();
  });

  it('every shortcut has a description in both languages', () => {
    for (const lang of ['tr', 'en']) {
      setLanguage(lang);
      for (const s of SHORTCUTS) expect(t(`shortcuts.${s.action}`)).not.toBe(`shortcuts.${s.action}`);
    }
    setLanguage('tr');
  });
});
