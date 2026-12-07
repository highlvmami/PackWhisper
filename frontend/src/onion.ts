// C2 + C9 helpers: field ↔ byte mapping for the packet onion and the hex view.
import type { ProtocolField, ProtocolLayer } from './types';

export interface FieldRef {
  layerIndex: number;
  /** Path of child indexes inside the layer, e.g. [3, 1] = fields[3].children[1]. */
  path: number[];
  field: ProtocolField;
}

/** All fields of all layers, depth first, with their position. */
export function allFields(layers: readonly ProtocolLayer[]): FieldRef[] {
  const out: FieldRef[] = [];
  const walk = (layerIndex: number, fields: readonly ProtocolField[], path: number[]) => {
    fields.forEach((field, i) => {
      out.push({ layerIndex, path: [...path, i], field });
      if (field.children?.length) walk(layerIndex, field.children, [...path, i]);
    });
  };
  layers.forEach((layer, index) => walk(index, layer.fields, []));
  return out;
}

/** The most specific field covering byte `offset` (smallest range; deeper field wins ties). */
export function fieldAtOffset(layers: readonly ProtocolLayer[], offset: number): FieldRef | null {
  let best: FieldRef | null = null;
  for (const ref of allFields(layers)) {
    const f = ref.field;
    if (f.length <= 0 || offset < f.offset || offset >= f.offset + f.length) continue;
    if (
      best === null
      || f.length < best.field.length
      || (f.length === best.field.length && (ref.layerIndex > best.layerIndex || ref.path.length > best.path.length))
    ) best = ref;
  }
  return best;
}

/** Innermost layer whose header covers the byte, or whose payload does when no header does. */
export function layerAtOffset(layers: readonly ProtocolLayer[], offset: number): number {
  for (let i = layers.length - 1; i >= 0; i--) {
    const l = layers[i];
    if (offset >= l.offset && offset < l.offset + Math.max(l.headerLength, 1)) return i;
  }
  for (let i = layers.length - 1; i >= 0; i--) {
    const l = layers[i];
    if (offset >= l.offset && offset < l.offset + l.totalLength) return i;
  }
  return -1;
}

export function fieldId(ref: Pick<FieldRef, 'layerIndex' | 'path'>): string {
  return `${ref.layerIndex}:${ref.path.join('.')}`;
}

export function decodeBase64(base64: string): Uint8Array {
  return Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
}
