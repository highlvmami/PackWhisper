// G6 — keyboard shortcuts. One table drives both the key handling and the "?" help screen.

export type ShortcutAction =
  | 'captureToggle' | 'openFile' | 'playPause' | 'stepBack' | 'stepForward' | 'goLive'
  | 'focusFilter' | 'clearFilter' | 'tab1' | 'tab2' | 'tab3' | 'tab4' | 'tab5' | 'tab6' | 'tab7'
  | 'palette' | 'uiZoomIn' | 'uiZoomOut' | 'uiZoomReset' | 'toggleLeft' | 'toggleRight' | 'menu'
  | 'toggleTheme' | 'help' | 'zoomIn' | 'zoomOut' | 'bookmark' | 'save' | 'markPacket' | 'nextMark' | 'prevMark' | 'timeRef' | 'diff';

export interface Shortcut {
  action: ShortcutAction;
  /** Display form, e.g. "Ctrl+E". */
  keys: string;
  ctrl?: boolean;
  shift?: boolean;
  key: string;
  /** Also fires while typing in an input field. */
  inInputs?: boolean;
}

export const SHORTCUTS: readonly Shortcut[] = [
  { action: 'captureToggle', keys: 'Ctrl+E', ctrl: true, key: 'e', inInputs: true },
  { action: 'openFile', keys: 'Ctrl+O', ctrl: true, key: 'o', inInputs: true },
  { action: 'save', keys: 'Ctrl+S', ctrl: true, key: 's', inInputs: true },
  { action: 'bookmark', keys: 'B', key: 'b' },
  { action: 'markPacket', keys: 'M', key: 'm' },
  { action: 'prevMark', keys: 'Shift+N', shift: true, key: 'n' },
  { action: 'nextMark', keys: 'N', key: 'n' },
  { action: 'timeRef', keys: 'T', key: 't' },
  { action: 'diff', keys: 'D', key: 'd' },
  { action: 'playPause', keys: 'Space', key: ' ' },
  { action: 'stepBack', keys: '←', key: 'arrowleft' },
  { action: 'stepForward', keys: '→', key: 'arrowright' },
  { action: 'goLive', keys: 'End', key: 'end' },
  { action: 'focusFilter', keys: 'Ctrl+F  /', ctrl: true, key: 'f', inInputs: true },
  { action: 'clearFilter', keys: 'Esc', key: 'escape', inInputs: true },
  { action: 'tab1', keys: 'Ctrl+1', ctrl: true, key: '1', inInputs: true },
  { action: 'tab2', keys: 'Ctrl+2', ctrl: true, key: '2', inInputs: true },
  { action: 'tab3', keys: 'Ctrl+3', ctrl: true, key: '3', inInputs: true },
  { action: 'tab4', keys: 'Ctrl+4', ctrl: true, key: '4', inInputs: true },
  { action: 'tab5', keys: 'Ctrl+5', ctrl: true, key: '5', inInputs: true },
  { action: 'tab6', keys: 'Ctrl+6', ctrl: true, key: '6', inInputs: true },
  { action: 'tab7', keys: 'Ctrl+7', ctrl: true, key: '7', inInputs: true },
  { action: 'zoomIn', keys: '+', key: '+' },
  { action: 'zoomOut', keys: '-', key: '-' },
  { action: 'toggleTheme', keys: 'Ctrl+Shift+L', ctrl: true, shift: true, key: 'l', inInputs: true },
  { action: 'palette', keys: 'Ctrl+K', ctrl: true, key: 'k', inInputs: true },
  { action: 'palette', keys: 'Ctrl+Shift+P', ctrl: true, shift: true, key: 'p', inInputs: true },
  { action: 'toggleLeft', keys: 'Ctrl+B', ctrl: true, key: 'b', inInputs: true },
  { action: 'toggleRight', keys: 'Ctrl+Shift+B', ctrl: true, shift: true, key: 'b', inInputs: true },
  { action: 'uiZoomIn', keys: 'Ctrl+=', ctrl: true, key: '=', inInputs: true },
  { action: 'uiZoomIn', keys: 'Ctrl++', ctrl: true, key: '+', inInputs: true },
  { action: 'uiZoomOut', keys: 'Ctrl+-', ctrl: true, key: '-', inInputs: true },
  { action: 'uiZoomReset', keys: 'Ctrl+0', ctrl: true, key: '0', inInputs: true },
  { action: 'menu', keys: 'F10', key: 'f10', inInputs: true },
  { action: 'help', keys: '?', key: '?' },
];

export interface KeyLike {
  key: string;
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}

export interface Combo { ctrl: boolean; shift: boolean; key: string }

/** "Ctrl+Shift+X" to its parts; null when it has no key or uses an unsupported modifier (Alt is not supported). */
export function parseCombo(text: string): Combo | null {
  const parts = text.split('+').map((p) => p.trim()).filter(Boolean);
  if (text.trim().endsWith('++')) parts.push('+');
  let ctrl = false, shift = false, key = '';
  for (const part of parts) {
    const p = part.toLowerCase();
    if (p === 'ctrl') ctrl = true;
    else if (p === 'shift') shift = true;
    else if (key === '') key = p === 'space' ? ' ' : p === 'esc' ? 'escape' : p;
    else return null;
  }
  return key ? { ctrl, shift, key } : null;
}

/** The combination a key press makes, for the "press the new keys" box; null for a bare modifier or Alt. */
export function comboFromEvent(e: KeyLike): string | null {
  if (e.altKey) return null;
  const k = e.key;
  if (k === 'Control' || k === 'Shift' || k === 'Meta' || k === 'Alt') return null;
  const name = k === ' ' ? 'Space' : k.length === 1 ? k.toUpperCase() : k;
  return [e.ctrlKey || e.metaKey ? 'Ctrl' : '', e.shiftKey ? 'Shift' : '', name].filter(Boolean).join('+');
}

let overrides: Record<string, string> = {};
let active: readonly Shortcut[] = SHORTCUTS;

/** Applies the user's changes (item 23). An override replaces every default combination of its action. */
export function setShortcutOverrides(map: Record<string, string> | null | undefined): void {
  overrides = { ...(map ?? {}) };
  const out: Shortcut[] = [];
  for (const s of SHORTCUTS) {
    const o = overrides[s.action];
    if (o === undefined) { out.push(s); continue; }
    if (out.some((x) => x.action === s.action && x.keys === o)) continue;
    const c = parseCombo(o);
    if (!c) { out.push(s); continue; }
    out.push({ action: s.action, keys: o, ctrl: c.ctrl, shift: c.shift, key: c.key, inInputs: c.ctrl || s.inInputs });
  }
  active = out;
}

export function activeShortcuts(): readonly Shortcut[] { return active; }
export function shortcutOverrides(): Record<string, string> { return { ...overrides }; }

/** The action another shortcut already uses for this combination, or null. */
export function conflictFor(combo: string, action: ShortcutAction): ShortcutAction | null {
  const c = parseCombo(combo);
  if (!c) return null;
  for (const s of active) {
    if (s.action !== action && s.key === c.key && !!s.ctrl === c.ctrl && !!s.shift === c.shift) return s.action;
  }
  return null;
}

/** Finds the action for a key press. `typing` = focus is in a text field. */
export function matchShortcut(e: KeyLike, typing: boolean): ShortcutAction | null {
  if (e.altKey) return null;
  const key = e.key.toLowerCase();
  const ctrl = e.ctrlKey || e.metaKey;
  if (!typing && !ctrl && key === '/') return 'focusFilter';
  for (const s of active) {
    if (s.key !== key) continue;
    if (!!s.ctrl !== ctrl) continue;
    // Shift is part of the character for "?" and "+", so only check it where it is declared.
    if (s.shift && !e.shiftKey) continue;
    if (!s.shift && s.ctrl && e.shiftKey && s.key !== '+') continue;
    if (typing && !s.inInputs) continue;
    return s.action;
  }
  return null;
}
