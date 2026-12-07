// i18n (E5). Texts live in content/i18n/<lang>.json — never in code.
// Nested JSON is flattened to dotted keys: { capture: { start: "Başlat" } } -> "capture.start".
import tr from '@i18n/tr.json';
import en from '@i18n/en.json';

export type Language = 'tr' | 'en';
type Dict = Record<string, string>;

export function flatten(source: unknown, prefix = '', target: Dict = {}): Dict {
  if (source !== null && typeof source === 'object') {
    for (const [key, value] of Object.entries(source as Record<string, unknown>)) {
      flatten(value, prefix ? `${prefix}.${key}` : key, target);
    }
  } else if (prefix) {
    target[prefix] = String(source);
  }
  return target;
}

const dictionaries: Record<Language, Dict> = { tr: flatten(tr), en: flatten(en) };
const fallback: Language = 'tr';
let current: Language = 'tr';
const listeners = new Set<() => void>();

export function language(): Language {
  return current;
}

export function setLanguage(lang: string): void {
  const next: Language = lang === 'en' ? 'en' : 'tr';
  if (next === current) return;
  current = next;
  document.documentElement.lang = next;
  listeners.forEach((l) => l());
}

/** Re-render hook: called whenever the language changes. Returns an unsubscribe function. */
export function onLanguageChange(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Translate `key`, replacing `{name}` placeholders. Missing keys fall back to Turkish, then to the key. */
export function t(key: string, args?: Record<string, string | number>): string {
  let text = dictionaries[current][key] ?? dictionaries[fallback][key] ?? key;
  if (args) {
    for (const [name, value] of Object.entries(args)) {
      text = text.split(`{${name}}`).join(String(value));
    }
  }
  return text;
}

/** Keys present in one language but missing in the other (used by tests to keep files in sync). */
export function missingKeys(): { tr: string[]; en: string[] } {
  const trKeys = Object.keys(dictionaries.tr);
  const enKeys = Object.keys(dictionaries.en);
  return {
    tr: enKeys.filter((k) => !(k in dictionaries.tr)),
    en: trKeys.filter((k) => !(k in dictionaries.en)),
  };
}
