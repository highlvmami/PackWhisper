// Packet journey: the layers of one packet are wrapped on the way out (application to wire) and
// unwrapped on the way in. Pure step list, so the view stays small and testable.
import type { ProtocolLayer } from './types';

export type JourneyPhase = 'send' | 'wire' | 'receive';

export interface JourneyStep {
  phase: JourneyPhase;
  /** Layers shown, counted from the innermost (the application data) outwards. */
  shown: number;
  /** Index into the packet's layers (outer to inner) of the layer added or removed in this step; null for the wire. */
  layer: number | null;
}

/** Layers are ordered outer to inner. The first step shows the innermost layer alone. */
export function journeySteps(layers: readonly ProtocolLayer[]): JourneyStep[] {
  const count = layers.length;
  if (count === 0) return [];
  const steps: JourneyStep[] = [];
  for (let shown = 1; shown <= count; shown++) steps.push({ phase: 'send', shown, layer: count - shown });
  steps.push({ phase: 'wire', shown: count, layer: null });
  for (let shown = count - 1; shown >= 1; shown--) steps.push({ phase: 'receive', shown, layer: count - shown - 1 });
  return steps;
}

/** Width share (in percent) of each layer's own header, so that the picture roughly follows real sizes. */
export function layerWeights(layers: readonly ProtocolLayer[]): number[] {
  const sizes = layers.map((l, i) => Math.max(1, i === layers.length - 1 ? l.totalLength : l.headerLength));
  const total = sizes.reduce((a, b) => a + b, 0);
  const min = 8;
  const shares = sizes.map((s) => Math.max(min, (s / total) * 100));
  const sum = shares.reduce((a, b) => a + b, 0);
  return shares.map((s) => (s / sum) * 100);
}
