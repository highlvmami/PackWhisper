// P12/P13/P14 — every user action is a command: the menu bar, context menus, the Ctrl+K
// palette and keyboard shortcuts all run the same registry, so they never drift apart.

import { t } from './i18n';

export interface Command {
  id: string;
  /** i18n key of the label. */
  label: string;
  /** Computed label (file names, filters, tab names); wins over `label`. */
  text?: () => string;
  /** Shown next to the label, e.g. "Ctrl+O". */
  keys?: string;
  icon?: string;
  run: () => void;
  enabled?: () => boolean;
  /** Check mark in menus (toggles such as "Show left panel"). */
  checked?: () => boolean;
  /** Extra words the palette matches (English + Turkish synonyms). */
  keywords?: string;
}

export function commandLabel(c: Command): string {
  return c.text ? c.text() : t(c.label);
}

export interface MenuSeparator {
  separator: true;
}

export type MenuEntry = Command | MenuSeparator;

export function isSeparator(e: MenuEntry): e is MenuSeparator {
  return (e as MenuSeparator).separator === true;
}

export class CommandRegistry {
  private readonly commands = new Map<string, Command>();

  add(...commands: Command[]): void {
    for (const c of commands) this.commands.set(c.id, c);
  }

  get(id: string): Command | undefined {
    return this.commands.get(id);
  }

  all(): Command[] {
    return [...this.commands.values()];
  }

  /** Runs a command if it exists and is enabled. Returns true when it ran. */
  run(id: string): boolean {
    const c = this.commands.get(id);
    if (!c || (c.enabled && !c.enabled())) return false;
    c.run();
    return true;
  }
}

/** Lower-case, accents folded (ş→s, ı→i …) so "sifre" finds "Şifreli". */
export function fold(text: string): string {
  return text
    .toLocaleLowerCase('tr')
    .replace(/ı/g, 'i')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '');
}

/**
 * Palette scoring: every query character must appear in order. Consecutive matches and
 * matches at word starts score higher; returns -1 when it doesn't match at all.
 */
export function fuzzyScore(query: string, text: string): number {
  const q = fold(query).replace(/\s+/g, '');
  if (!q) return 0;
  const s = fold(text);
  let score = 0;
  let last = -2;
  let qi = 0;
  for (let i = 0; i < s.length && qi < q.length; i++) {
    if (s[i] !== q[qi]) continue;
    const wordStart = i === 0 || /[\s\-_./:(]/.test(s[i - 1]);
    score += 1 + (i === last + 1 ? 3 : 0) + (wordStart ? 2 : 0);
    last = i;
    qi++;
  }
  if (qi < q.length) return -1;
  // Shorter texts win ties: "Kaydet" before "Oturumu kaydet".
  return score - s.length * 0.01;
}

export interface Ranked<T> {
  item: T;
  score: number;
}

export function rank<T>(query: string, items: readonly T[], text: (item: T) => string): Ranked<T>[] {
  return items
    .map((item) => ({ item, score: fuzzyScore(query, text(item)) }))
    .filter((r) => r.score >= 0)
    .sort((a, b) => b.score - a.score);
}
