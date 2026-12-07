import { describe, expect, it } from 'vitest';
import { hexDump } from '../src/views/packetDetail';

describe('hexDump', () => {
  it('prints offset, hex and printable ASCII', () => {
    const base64 = btoa('GET / HTTP/1.1\r\n\x00\x01');
    const lines = hexDump(base64).split('\n');
    expect(lines).toHaveLength(2);
    expect(lines[0].startsWith('0000  47 45 54 20 2f')).toBe(true);
    expect(lines[0].endsWith('GET / HTTP/1.1..')).toBe(true);
    expect(lines[1].startsWith('0010  00 01')).toBe(true);
  });
});
