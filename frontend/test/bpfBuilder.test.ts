import { describe, expect, it } from 'vitest';
import { buildBpf, type BpfParts } from '../src/bpfBuilder';

const base: BpfParts = { protocol: '', direction: '', host: '', net: '', port: '', not: false };

describe('BPF builder', () => {
  it('combines the choices with and', () => {
    expect(buildBpf({ ...base, protocol: 'tcp', direction: 'dst', host: '10.0.0.5', port: '443' }).expression).toBe('tcp and dst host 10.0.0.5 and dst port 443');
  });
  it('uses portrange for ranges and not() for the inverse', () => {
    expect(buildBpf({ ...base, port: '8000-8100', not: true }).expression).toBe('not (portrange 8000-8100)');
  });
  it('rejects values that are not hosts, networks or ports', () => {
    expect(buildBpf({ ...base, host: '1.2.3.4; rm' }).error).toBe('host');
    expect(buildBpf({ ...base, net: '10.0.0.0' }).error).toBe('net');
    expect(buildBpf({ ...base, port: '70000' }).error).toBe('port');
  });
  it('gives an empty expression when nothing is chosen', () => {
    expect(buildBpf(base)).toEqual({ expression: '', error: null });
  });
});
