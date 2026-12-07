import { describe, expect, it } from 'vitest';
import { bitsPerSecond, formatRate, parseSack, sackBlocks, toRelative } from '../src/chartData';
import { baseName } from '../src/graph';
import { FrameMonitor, isReduced, perfSettings } from '../src/perf';
import { framePositions, safeFileName } from '../src/exportImage';
import { homeRegion } from '../src/views/mapView';

describe('chart data (C3, C4)', () => {
  it('parses SACK blocks and makes them relative with wrap-around', () => {
    expect(parseSack('SACK 100-200, 300-400')).toEqual([[100, 200], [300, 400]]);
    expect(parseSack('')).toEqual([]);
    expect(toRelative(5, 0xffff_fffb)).toBe(10);
    const blocks = sackBlocks([{ t: 1, value: 'SACK 1100-1200' }, { t: 2, value: 'SACK 5-1' }], 1000);
    expect(blocks).toEqual([{ t: 1, from: 100, to: 200 }]);
  });

  it('converts bytes per bucket into rates', () => {
    expect(bitsPerSecond(125, 1000)).toBe(1000);
    expect(bitsPerSecond(125, 500)).toBe(2000);
    expect(formatRate(1_500_000)).toBe('1.5 Mbit/s');
    expect(formatRate(340_000)).toBe('340 kbit/s');
    expect(formatRate(12)).toBe('12 bit/s');
  });
});

describe('connection graph (C6)', () => {
  it('groups subdomains under their registrable-looking base', () => {
    expect(baseName('a.cdn.example.com')).toBe('example.com');
    expect(baseName('example.com')).toBe('example.com');
    expect(baseName('93.184.216.34')).toBe('93.184.216.34');
    expect(baseName('2001:db8::1')).toBe('2001:db8::1');
  });
});

describe('performance mode (H6)', () => {
  it('follows the setting, and auto follows detection or reduced motion', () => {
    expect(isReduced('on', false, false)).toBe(true);
    expect(isReduced('off', true, true)).toBe(false);
    expect(isReduced('auto', true, false)).toBe(true);
    expect(isReduced('auto', false, true)).toBe(true);
    expect(isReduced('auto', false, false)).toBe(false);
    expect(perfSettings(true)).not.toEqual(perfSettings(false));
  });

  it('fires once when most frames are slow, and ignores background pauses', () => {
    let fired = 0;
    const m = new FrameMonitor(() => fired++, 40, 10, 0.6);
    let t = 0;
    m.frame(t);
    t += 5000; // tab was in the background
    m.frame(t);
    for (let i = 0; i < 12; i++) m.frame((t += 80));
    expect(fired).toBe(1);
    for (let i = 0; i < 30; i++) m.frame((t += 80));
    expect(fired).toBe(1);
  });

  it('does not fire on a smooth run', () => {
    let fired = 0;
    const m = new FrameMonitor(() => fired++, 40, 10, 0.6);
    for (let i = 0; i < 50; i++) m.frame(i * 16);
    expect(fired).toBe(0);
  });
});

describe('image export (G5)', () => {
  it('makes safe file names and frame positions', () => {
    expect(safeFileName('a/b:c', 'png')).toBe('a_b_c.png');
    expect(safeFileName('   ', 'svg')).toBe('packwhisper.svg');
    const f = framePositions(0, 10, 5);
    expect(f).toHaveLength(5);
    expect(f[f.length - 1]).toBeCloseTo(10);
    expect(framePositions(5, 5)).toEqual([5]);
  });
});

describe('map (C5)', () => {
  it('guesses the home region from the browser language', () => {
    expect(homeRegion('tr-TR')).toBe('TR');
    expect(homeRegion('en_gb')).toBe('GB');
    expect(homeRegion('en')).toBeNull();
  });
});
