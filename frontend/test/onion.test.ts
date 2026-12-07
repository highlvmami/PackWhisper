import { describe, expect, it } from 'vitest';
import { fieldAtOffset, fieldId, layerAtOffset } from '../src/onion';
import type { ProtocolLayer } from '../src/types';

const layers: ProtocolLayer[] = [
  { protocolId: 'eth', displayName: 'Ethernet II', offset: 0, headerLength: 14, totalLength: 60, summary: '', fields: [
    { key: 'eth.dst', value: 'aa', offset: 0, length: 6 },
    { key: 'eth.src', value: 'bb', offset: 6, length: 6 },
    { key: 'eth.type', value: 'IPv4', offset: 12, length: 2 },
  ] },
  { protocolId: 'ipv4', displayName: 'IPv4', offset: 14, headerLength: 20, totalLength: 46, summary: '', fields: [
    { key: 'ip.ttl', value: '64', offset: 22, length: 1 },
  ] },
  { protocolId: 'tcp', displayName: 'TCP', offset: 34, headerLength: 20, totalLength: 26, summary: '', fields: [
    { key: 'tcp.flags', value: 'SYN', offset: 46, length: 2, children: [
      { key: 'tcp.flags.syn', value: '1', offset: 47, length: 1, bitMask: 2 },
      { key: 'tcp.flags.ack', value: '0', offset: 47, length: 1, bitMask: 16 },
    ] },
  ] },
];

describe('packet onion ↔ hex mapping (C2, C9)', () => {
  it('finds the field of a byte', () => {
    expect(fieldAtOffset(layers, 3)?.field.key).toBe('eth.dst');
    expect(fieldAtOffset(layers, 22)?.field.key).toBe('ip.ttl');
    expect(fieldAtOffset(layers, 46)?.field.key).toBe('tcp.flags');
  });

  it('prefers the most specific field', () => {
    const ref = fieldAtOffset(layers, 47)!;
    expect(ref.field.key).toBe('tcp.flags.syn');
    expect(fieldId(ref)).toBe('2:0.0');
  });

  it('returns null for bytes without a field', () => {
    expect(fieldAtOffset(layers, 15)).toBeNull();
  });

  it('assigns every byte to the innermost layer', () => {
    expect(layerAtOffset(layers, 0)).toBe(0);
    expect(layerAtOffset(layers, 20)).toBe(1);
    expect(layerAtOffset(layers, 40)).toBe(2);
    expect(layerAtOffset(layers, 58)).toBe(2);
    expect(layerAtOffset(layers, 99)).toBe(-1);
  });
});
