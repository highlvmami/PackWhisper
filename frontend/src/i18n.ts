// i18n (E5). Texts live in content/i18n/<lang>.json — never in code.
// Nested JSON is flattened to dotted keys: { capture: { start: "Başlat" } } -> "capture.start".
import tr from '@i18n/tr.json';
import en from '@i18n/en.json';
import de from '@i18n/de.json';
import es from '@i18n/es.json';

export type Language = 'tr' | 'en' | 'de' | 'es';

/** Languages of the interface. German and Spanish are machine translated first versions (see docs/TRANSLATING.md). */
export const LANGUAGES: readonly Language[] = ['tr', 'en', 'de', 'es'];

const LOCALES: Record<Language, string> = { tr: 'tr-TR', en: 'en-GB', de: 'de-DE', es: 'es-ES' };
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

const dictionaries: Record<Language, Dict> = { tr: flatten(tr), en: flatten(en), de: flatten(de), es: flatten(es) };
const fallback: Language = 'tr';
let current: Language = 'tr';
const listeners = new Set<() => void>();

export function language(): Language {
  return current;
}

export function setLanguage(lang: string): void {
  const next: Language = (LANGUAGES as readonly string[]).includes(lang) ? (lang as Language) : 'tr';
  if (next === current) return;
  current = next;
  document.documentElement.lang = next;
  listeners.forEach((l) => l());
}

/** BCP 47 locale for dates and numbers. */
export function locale(): string {
  return LOCALES[current];
}

/** Lessons, explanations and glossary exist in Turkish and English only; other languages show the English text. */
export function contentLanguage(): 'tr' | 'en' {
  return current === 'tr' ? 'tr' : 'en';
}

/** Re-render hook: called whenever the language changes. Returns an unsubscribe function. */
export function onLanguageChange(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Translate `key`, replacing `{name}` placeholders. Missing keys fall back to English (for German and Spanish), then Turkish, then to the key. */
export function t(key: string, args?: Record<string, string | number>): string {
  let text = dictionaries[current][key] ?? dictionaries.en[key] ?? dictionaries[fallback][key] ?? key;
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
