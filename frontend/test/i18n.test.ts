import { describe, expect, it } from 'vitest';
import { flatten, missingKeys, setLanguage, t } from '../src/i18n';

describe('i18n', () => {
  it('flattens nested objects to dotted keys', () => {
    expect(flatten({ a: { b: 'x', c: { d: 'y' } } })).toEqual({ 'a.b': 'x', 'a.c.d': 'y' });
  });

  it('defaults to Turkish and switches instantly', () => {
    setLanguage('tr');
    expect(t('capture.start')).toBe('Başlat');
    setLanguage('en');
    expect(t('capture.start')).toBe('Start');
    setLanguage('tr');
  });

  it('replaces placeholders and falls back to the key', () => {
    expect(t('status.packets', { count: 3 })).toBe('3 paket');
    expect(t('does.not.exist')).toBe('does.not.exist');
  });

  it('keeps Turkish and English files in sync', () => {
    expect(missingKeys()).toEqual({ tr: [], en: [] });
  });
});
