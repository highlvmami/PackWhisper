import { describe, expect, it } from 'vitest';
import { bitsDrawing, bitsOf, partBlocks, partsDrawing } from '../src/subnetDrawing';
import type { SubnetInfo, SubnetPart } from '../src/toolsTypes';

const info = (network: string, prefix: number): SubnetInfo => ({
  version: '4', input: '', address: network, network, prefix, netmask: '', wildcard: '', broadcast: null, firstUsable: '', lastUsable: '',
  totalAddresses: '', usableHosts: '', binaryAddress: '', binaryNetwork: '', binaryMask: '',
});
const part = (name: string, network: string, prefix: number): SubnetPart => ({ name, requested: 0, subnet: info(network, prefix) });

describe('subnet drawing', () => {
  it('keeps only the bits of a dotted binary address', () => {
    expect(bitsOf('11000000.10101000.00000001.00000000')).toHaveLength(32);
    expect(bitsOf('2001:0db8')).toBe('0010');
  });

  it('draws one cell per bit and marks the prefix boundary', () => {
    const svg = bitsDrawing('11000000.10101000.00000001.00000000', 24, { network: 'Network', host: 'Host' });
    expect((svg.match(/class="sd-bit sd-net" x="\d+" y="\d+" width="16"/g) ?? []).length).toBe(24);
    expect((svg.match(/class="sd-bit sd-host" x="\d+" y="\d+" width="16"/g) ?? []).length).toBe(8);
    expect(svg).toContain('sd-boundary');
  });

  it('uses four rows for IPv6', () => {
    const svg = bitsDrawing('0'.repeat(128), 64, { network: 'N', host: 'H' });
    expect(svg).toContain('viewBox="0 0 ');
    expect((svg.match(/<text class="sd-text"/g) ?? []).length).toBe(128);
  });

  it('gives parts their share of the parent and shows the remainder', () => {
    const blocks = partBlocks(24, [part('A', '10.0.0.0', 25), part('B', '10.0.0.128', 26)], 'Free');
    expect(blocks.map((b) => b.share)).toEqual([0.5, 0.25, 0.25]);
    expect(blocks[2]).toMatchObject({ free: true, label: '25 %' });
  });

  it('escapes names in the parts drawing', () => {
    const svg = partsDrawing(info('10.0.0.0', 24), [part('<b>x</b>', '10.0.0.0', 25)], 'Free');
    expect(svg).not.toContain('<b>');
    expect(svg).toContain('&lt;b&gt;');
  });
});
