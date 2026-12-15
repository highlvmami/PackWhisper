import { describe, expect, it } from 'vitest';
import { flatten, LANGUAGES, locale, setLanguage, t } from '../src/i18n';
import en from '../../content/i18n/en.json';
import de from '../../content/i18n/de.json';
import es from '../../content/i18n/es.json';

const placeholders = (text: string) => [...text.matchAll(/\{[A-Za-z0-9_]+\}/g)].map((m) => m[0]).sort();

describe('extra interface languages', () => {
  const english = flatten(en);

  for (const [name, dict] of [['de', de], ['es', es]] as const) {
    it(`${name} only has keys that exist in English and keeps every placeholder`, () => {
      const own = flatten(dict);
      expect(Object.keys(own).length).toBeGreaterThan(1500);
      for (const [key, text] of Object.entries(own)) {
        expect(english[key], key).toBeDefined();
        expect(placeholders(text), key).toEqual(placeholders(english[key]));
        expect(text.trim(), key).not.toBe('');
      }
    });
  }

  it('lists the four languages and picks locales for them', () => {
    expect(LANGUAGES).toEqual(['tr', 'en', 'de', 'es']);
    setLanguage('de');
    expect(locale()).toBe('de-DE');
    expect(t('capture.start')).toBe('Starten');
    setLanguage('es');
    expect(t('capture.start')).toBe('Iniciar');
    setLanguage('tr');
  });

  it('falls back to English for keys that are not translated', () => {
    setLanguage('de');
    expect(t('events.TcpSyn')).toBe('SYN');
    expect(t('does.not.exist')).toBe('does.not.exist');
    setLanguage('tr');
  });
});
