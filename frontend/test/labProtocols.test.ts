import { describe, expect, it } from 'vitest';
import { simulateSpoofing, simulateTlsHandshake, type SpoofParams, type TlsParams } from '../src/labProtocols';

const tls = (o: Partial<TlsParams>): TlsParams => ({ version: '1.3', resumption: false, earlyData: false, clientCert: false, rttMs: 100, ...o });
const spoof = (o: Partial<SpoofParams>): SpoofParams => ({ protocol: 'arp', staticEntry: false, ignoreUnsolicited: false, inspection: false, monitoring: false, dnssec: false, randomPort: false, encryptedDns: false, ...o });

describe('TLS handshake model', () => {
  it('needs two round trips in TLS 1.2 and one in TLS 1.3', () => {
    expect(simulateTlsHandshake(tls({ version: '1.2' })).roundTrips).toBe(2);
    expect(simulateTlsHandshake(tls({ version: '1.3' })).roundTrips).toBe(1);
  });
  it('resumption halves TLS 1.2 and early data removes the wait in TLS 1.3', () => {
    expect(simulateTlsHandshake(tls({ version: '1.2', resumption: true })).roundTrips).toBe(1);
    const early = simulateTlsHandshake(tls({ resumption: true, earlyData: true }));
    expect(early.readyMs).toBe(0);
    expect(early.earlyDataRisk).toBe(true);
  });
  it('sends the application data last', () => {
    const r = simulateTlsHandshake(tls({ version: '1.2', clientCert: true }));
    expect(r.steps[r.steps.length - 1].key).toBe('lab.tls.msg.appData');
    expect(r.steps.some((s) => s.key.endsWith('certificateRequest'))).toBe(true);
  });
});

describe('forged answer model', () => {
  it('lets a forged ARP reply through only without any defence', () => {
    expect(simulateSpoofing(spoof({})).verdict).toBe('exposed');
    expect(simulateSpoofing(spoof({ staticEntry: true })).stoppedBy).toBe('staticEntry');
    expect(simulateSpoofing(spoof({ inspection: true, staticEntry: true })).stoppedBy).toBe('inspection');
  });
  it('makes a forged DNS answer hard to guess with a random port and impossible with DNSSEC or encryption', () => {
    expect(simulateSpoofing(spoof({ protocol: 'dns' })).odds).toBe('1 / 65,536');
    expect(simulateSpoofing(spoof({ protocol: 'dns', randomPort: true })).verdict).toBe('unlikely');
    expect(simulateSpoofing(spoof({ protocol: 'dns', dnssec: true })).verdict).toBe('protected');
    expect(simulateSpoofing(spoof({ protocol: 'dns', encryptedDns: true })).stoppedBy).toBe('encryptedDns');
  });
});

import enDict from '../../content/i18n/en.json';
import trDict from '../../content/i18n/tr.json';

describe('lab texts', () => {
  it('has a text in both languages for every message the models can produce', () => {
    const keys = new Set<string>();
    for (const version of ['1.2', '1.3'] as const) for (const resumption of [false, true]) for (const clientCert of [false, true]) for (const earlyData of [false, true]) {
      simulateTlsHandshake(tls({ version, resumption, clientCert, earlyData })).steps.forEach((s) => keys.add(s.key));
    }
    for (const protocol of ['arp', 'dns'] as const) for (const mask of [0, 1, 2, 4, 8]) {
      const p = spoof({ protocol, staticEntry: !!(mask & 1), ignoreUnsolicited: !!(mask & 2), inspection: !!(mask & 4), dnssec: !!(mask & 1) && protocol === 'dns', encryptedDns: !!(mask & 8) && protocol === 'dns', randomPort: !!(mask & 2) && protocol === 'dns' });
      simulateSpoofing(p).steps.forEach((s) => keys.add(s.key));
    }
    for (const [lang, dict] of [['en', enDict], ['tr', trDict]] as const) {
      for (const key of keys) {
        const value = key.split('.').reduce<unknown>((o, k) => (o as Record<string, unknown> | undefined)?.[k], dict);
        expect(typeof value, `${lang}: ${key}`).toBe('string');
      }
    }
  });
});
