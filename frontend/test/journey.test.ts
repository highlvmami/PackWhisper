import { describe, expect, it } from 'vitest';
import { journeySteps, layerWeights } from '../src/journey';
import type { ProtocolLayer } from '../src/types';
import trJson from '../../content/i18n/tr.json';
import enJson from '../../content/i18n/en.json';

const layer = (name: string, header: number, total: number): ProtocolLayer => ({ protocolId: name, displayName: name, offset: 0, headerLength: header, totalLength: total, summary: '', fields: [] });
const layers = [layer('Ethernet', 14, 74), layer('IPv4', 20, 60), layer('TCP', 20, 40), layer('HTTP', 20, 20)];

describe('journey', () => {
  it('wraps from the inside out, crosses the wire and unwraps again', () => {
    const steps = journeySteps(layers);
    expect(steps.map((s) => s.phase)).toEqual(['send', 'send', 'send', 'send', 'wire', 'receive', 'receive', 'receive']);
    expect(steps[0]).toMatchObject({ shown: 1, layer: 3 });
    expect(steps[3]).toMatchObject({ shown: 4, layer: 0 });
    expect(steps[4].layer).toBeNull();
    expect(steps[5]).toMatchObject({ shown: 3, layer: 0 });
    expect(steps[7]).toMatchObject({ shown: 1, layer: 2 });
  });

  it('has no steps for a packet without layers', () => {
    expect(journeySteps([])).toEqual([]);
  });

  it('gives every layer a visible share that adds up to 100', () => {
    const w = layerWeights(layers);
    expect(w.every((x) => x >= 5)).toBe(true);
    expect(w.reduce((a, b) => a + b, 0)).toBeCloseTo(100, 5);
  });

  it('has texts in both languages', () => {
    for (const j of [trJson, enJson] as any[]) {
      for (const k of ['title', 'help', 'sender', 'wire', 'receiver', 'adds', 'removes', 'onWire', 'play', 'pause']) expect(j.journey[k], k).toBeTruthy();
      expect(j.cmd.journey).toBeTruthy();
    }
  });
});
