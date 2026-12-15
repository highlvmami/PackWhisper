import { describe, expect, it } from 'vitest';
import { SERIES_COLORS, setPalette } from '../src/views/chartKit';
import enDict from '../../content/i18n/en.json';
import trDict from '../../content/i18n/tr.json';

describe('colour palette', () => {
  it('switches the shared series colours in place and back', () => {
    const standard = [...SERIES_COLORS];
    setPalette('colorBlind');
    expect(SERIES_COLORS).toHaveLength(standard.length);
    expect(SERIES_COLORS).not.toEqual(standard);
    expect(new Set(SERIES_COLORS).size).toBe(SERIES_COLORS.length);
    setPalette('standard');
    expect(SERIES_COLORS).toEqual(standard);
  });

  it('has texts for both palettes in both languages', () => {
    for (const dict of [enDict, trDict]) {
      expect(dict.settings.palettes.standard).toBeTruthy();
      expect(dict.settings.palettes.colorBlind).toBeTruthy();
      expect(dict.a11y.sparkline).toContain('{last}');
    }
  });
});
