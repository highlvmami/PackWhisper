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

/** Finds the action for a key press. `typing` = focus is in a text field. */
export function matchShortcut(e: KeyLike, typing: boolean): ShortcutAction | null {
  if (e.altKey) return null;
  const key = e.key.toLowerCase();
  const ctrl = e.ctrlKey || e.metaKey;
  if (!typing && !ctrl && key === '/') return 'focusFilter';
  for (const s of SHORTCUTS) {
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
