import { describe, expect, it } from 'vitest';
import { parseVlsm, rttChartSvg } from '../src/views/toolsView';
import tr from '../../content/i18n/tr.json';
import en from '../../content/i18n/en.json';

function keys(o: unknown, prefix = ''): string[] {
  return Object.entries(o as Record<string, unknown>).flatMap(([k, v]) => (typeof v === 'object' && v !== null ? keys(v, `${prefix}${k}.`) : [`${prefix}${k}`]));
}

describe('tools view helpers', () => {
  it('parses VLSM lines with spaces, commas and bare numbers', () => {
    expect(parseVlsm('Sales 50\nStorage,20\n\n10')).toEqual([
      { name: 'Sales', hosts: 50 }, { name: 'Storage', hosts: 20 }, { name: '#3', hosts: 10 },
    ]);
  });

  it('ignores lines without a count', () => {
    expect(parseVlsm('hello')).toEqual([]);
  });

  it('draws one bar per answered probe and a mark for lost ones', () => {
    const svg = rttChartSvg([10, null, 20]);
    expect(svg.match(/<rect/g)?.length).toBe(2);
    expect(svg).toContain('×');
    expect(rttChartSvg([])).toBe('');
  });

  it('has the same tools texts in Turkish and English', () => {
    expect(keys((tr as Record<string, unknown>).tools).sort()).toEqual(keys((en as Record<string, unknown>).tools).sort());
  });
});
