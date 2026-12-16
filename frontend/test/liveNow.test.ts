import { describe, expect, it } from 'vitest';
import { byteSnapshot, isProblemKind, liveNow } from '../src/liveNow';
import type { ConnectionInfo, NetEventDto } from '../src/types';

const conn = (key: string, app: string | null, bytes: number, domain: string | null = null): ConnectionInfo =>
  ({ key, app, domain, bytesFromClient: bytes, bytesFromServer: 0, server: { address: '1.2.3.4', port: 443 } }) as unknown as ConnectionInfo;

describe('liveNow', () => {
  it('picks the application with the most new bytes', () => {
    const before = byteSnapshot([conn('a', 'chrome.exe', 100), conn('b', 'steam.exe', 100)]);
    const now = [conn('a', 'chrome.exe', 600), conn('b', 'steam.exe', 5100), conn('c', 'chrome.exe', 200)];
    const r = liveNow(now, before, 5);
    expect(r.talker).toEqual({ name: 'steam.exe', bytes: 5000 });
    expect(r.bytesPerSecond).toBe(1140);
  });

  it('falls back to the server name when the application is unknown', () => {
    const r = liveNow([conn('a', null, 10, 'example.com')], new Map(), 1);
    expect(r.talker?.name).toBe('example.com');
  });

  it('is empty when nothing moved', () => {
    const c = [conn('a', 'x', 5)];
    expect(liveNow(c, byteSnapshot(c), 5).talker).toBeNull();
  });

  it('finds the latest recent problem event', () => {
    const ev = (t: number, kind: string) => ({ t, kind, seq: t }) as unknown as NetEventDto;
    const r = liveNow([], new Map(), 5, [ev(1, 'tcp.retransmission'), ev(5, 'dns.query'), ev(4, 'tcp.reset')], 1 + 1);
    expect(r.problem?.kind).toBe('tcp.reset');
    expect(isProblemKind('http.request')).toBe(false);
  });
});
