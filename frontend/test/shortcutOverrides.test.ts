import { afterEach, describe, expect, it } from 'vitest';
import { comboFromEvent, conflictFor, matchShortcut, parseCombo, setShortcutOverrides } from '../src/shortcuts';

const press = (key: string, mods: { ctrl?: boolean; shift?: boolean } = {}) =>
  ({ key, ctrlKey: !!mods.ctrl, shiftKey: !!mods.shift, altKey: false, metaKey: false });

describe('shortcut overrides', () => {
  afterEach(() => setShortcutOverrides(null));

  it('parses and formats combinations', () => {
    expect(parseCombo('Ctrl+Shift+X')).toEqual({ ctrl: true, shift: true, key: 'x' });
    expect(parseCombo('Ctrl+Alt+X')).toBeNull();
    expect(comboFromEvent(press('x', { ctrl: true }))).toBe('Ctrl+X');
    expect(comboFromEvent(press('Control', { ctrl: true }))).toBeNull();
  });

  it('replaces the default combination of an action', () => {
    setShortcutOverrides({ captureToggle: 'Ctrl+G' });
    expect(matchShortcut(press('g', { ctrl: true }), false)).toBe('captureToggle');
    expect(matchShortcut(press('e', { ctrl: true }), false)).toBeNull();
  });

  it('detects a clash with another action', () => {
    expect(conflictFor('Ctrl+O', 'captureToggle')).toBe('openFile');
    expect(conflictFor('Ctrl+G', 'captureToggle')).toBeNull();
  });
});
