// Item 25: two explanatory experiments that run entirely in the UI (no capture, no packets are ever sent):
// the TLS handshake step by step, and what an ARP or DNS cache does with a forged answer depending on the defences in place.
// The second one is about defence: it shows which setting stops a forged reply and how it would look in a capture.

export interface ProtoStep {
  timeMs: number;
  key: string;
  args: Record<string, string>;
  important: boolean;
  from: 'client' | 'server' | 'network' | 'cache';
  encrypted: boolean;
}

// ---------- TLS handshake ----------

export interface TlsParams { version: '1.2' | '1.3'; resumption: boolean; earlyData: boolean; clientCert: boolean; rttMs: number }
export interface TlsResult { steps: ProtoStep[]; roundTrips: number; readyMs: number; earlyDataRisk: boolean }

export function simulateTlsHandshake(p: TlsParams): TlsResult {
  const ow = Math.max(0.5, p.rttMs) / 2;
  const steps: ProtoStep[] = [];
  const add = (timeMs: number, id: string, from: ProtoStep['from'], encrypted: boolean, important = true): void => {
    steps.push({ timeMs, key: `lab.tls.msg.${id}`, args: { version: p.version }, important, from, encrypted });
  };
  const early = p.version === '1.3' && p.resumption && p.earlyData;
  let ready: number;
  if (p.version === '1.2') {
    if (p.resumption) {
      add(0, 'clientHelloResume12', 'client', false);
      add(ow, 'serverHelloResume12', 'server', false);
      add(ow, 'changeCipherSpec', 'server', false, false);
      add(ow, 'finished', 'server', true);
      add(2 * ow, 'changeCipherSpec', 'client', false, false);
      add(2 * ow, 'finished', 'client', true);
      ready = 2 * ow;
    } else {
      add(0, 'clientHello', 'client', false);
      add(ow, 'serverHello', 'server', false);
      add(ow, 'certificate', 'server', false);
      add(ow, 'serverKeyExchange', 'server', false, false);
      if (p.clientCert) add(ow, 'certificateRequest', 'server', false, false);
      add(ow, 'serverHelloDone', 'server', false, false);
      if (p.clientCert) { add(2 * ow, 'clientCertificate', 'client', false); add(2 * ow, 'certificateVerify', 'client', false, false); }
      add(2 * ow, 'clientKeyExchange', 'client', false);
      add(2 * ow, 'changeCipherSpec', 'client', false, false);
      add(2 * ow, 'finished', 'client', true);
      add(3 * ow, 'changeCipherSpec', 'server', false, false);
      add(3 * ow, 'finished', 'server', true);
      ready = 4 * ow;
    }
  } else if (p.resumption) {
    add(0, 'clientHelloPsk', 'client', false);
    if (early) add(0, 'earlyData', 'client', true);
    add(ow, 'serverHelloPsk', 'server', false);
    add(ow, 'encryptedExtensions', 'server', true, false);
    add(ow, 'finished', 'server', true);
    add(2 * ow, 'finished', 'client', true);
    ready = early ? 0 : 2 * ow;
  } else {
    add(0, 'clientHello13', 'client', false);
    add(ow, 'serverHello13', 'server', false);
    add(ow, 'encryptedExtensions', 'server', true, false);
    if (p.clientCert) add(ow, 'certificateRequest', 'server', true, false);
    add(ow, 'certificate', 'server', true);
    add(ow, 'certificateVerify', 'server', true, false);
    add(ow, 'finished', 'server', true);
    if (p.clientCert) { add(2 * ow, 'clientCertificate', 'client', true); add(2 * ow, 'certificateVerify', 'client', true, false); }
    add(2 * ow, 'finished', 'client', true);
    ready = 2 * ow;
  }
  add(ready, 'appData', 'client', true);
  steps.sort((a, b) => a.timeMs - b.timeMs);
  return { steps, readyMs: ready, roundTrips: Math.round((ready / (2 * ow)) * 10) / 10, earlyDataRisk: early };
}

// ---------- forged answers in caches ----------

export interface SpoofParams {
  protocol: 'arp' | 'dns';
  // ARP defences
  staticEntry: boolean; ignoreUnsolicited: boolean; inspection: boolean; monitoring: boolean;
  // DNS defences
  dnssec: boolean; randomPort: boolean; encryptedDns: boolean;
}

export type SpoofVerdict = 'protected' | 'unlikely' | 'exposed';
export interface SpoofResult { steps: ProtoStep[]; verdict: SpoofVerdict; stoppedBy: string | null; odds: string | null }

export function simulateSpoofing(p: SpoofParams): SpoofResult {
  return p.protocol === 'arp' ? arpCase(p) : dnsCase(p);
}

const step = (steps: ProtoStep[], timeMs: number, id: string, from: ProtoStep['from'], args: Record<string, string> = {}, important = true): void => {
  steps.push({ timeMs, key: `lab.spoof.msg.${id}`, args, important, from, encrypted: false });
};

function arpCase(p: SpoofParams): SpoofResult {
  const steps: ProtoStep[] = [];
  step(steps, 0, 'arpAsk', 'client');
  step(steps, 1, 'arpReply', 'network');
  step(steps, 1, 'arpCacheLearned', 'cache');
  step(steps, 60000, 'arpForged', 'network');
  let stoppedBy: string | null = null;
  if (p.inspection) stoppedBy = 'inspection';
  else if (p.staticEntry) stoppedBy = 'staticEntry';
  else if (p.ignoreUnsolicited) stoppedBy = 'ignoreUnsolicited';
  if (stoppedBy) {
    step(steps, 60000, `arpStopped_${stoppedBy}`, stoppedBy === 'inspection' ? 'network' : 'cache');
    step(steps, 60001, 'arpCacheKept', 'cache');
  } else {
    step(steps, 60000, 'arpAccepted', 'cache');
    step(steps, 60001, 'arpTrafficMisdirected', 'network');
  }
  step(steps, 60002, p.monitoring ? 'arpSeenMonitoring' : 'arpSeenCapture', 'network', {}, true);
  return { steps, verdict: stoppedBy ? 'protected' : 'exposed', stoppedBy, odds: null };
}

function dnsCase(p: SpoofParams): SpoofResult {
  const steps: ProtoStep[] = [];
  const idBits = 16;
  const portBits = p.randomPort ? 16 : 0;
  step(steps, 0, p.randomPort ? 'dnsAskRandomPort' : 'dnsAskFixedPort', 'client');
  step(steps, 5, 'dnsForged', 'network');
  let stoppedBy: string | null = null;
  if (p.encryptedDns) stoppedBy = 'encryptedDns';
  else if (p.dnssec) stoppedBy = 'dnssec';
  if (stoppedBy) {
    step(steps, 6, `dnsStopped_${stoppedBy}`, 'cache');
    step(steps, 30, 'dnsRealKept', 'cache');
    step(steps, 31, 'dnsSeenCapture', 'network', {}, true);
    return { steps, verdict: 'protected', stoppedBy, odds: null };
  }
  const bits = idBits + portBits;
  const odds = `1 / ${(2 ** bits).toLocaleString('en-US')}`;
  step(steps, 6, p.randomPort ? 'dnsGuessHard' : 'dnsGuessEasy', 'cache', { odds });
  step(steps, 31, 'dnsSeenCapture', 'network', {}, true);
  return { steps, verdict: p.randomPort ? 'unlikely' : 'exposed', stoppedBy: p.randomPort ? 'randomPort' : null, odds };
}
