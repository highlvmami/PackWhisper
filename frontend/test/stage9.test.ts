import { describe, expect, it } from 'vitest';
import {
  ARQ_FIELDS, LOST_FRACTION, TCP_FIELDS, arqSteps, clampStep, formatMs, niceTicks, packetProgress, readField, scale, scenarioFileName, scenarioJson, tcpSteps, toPercent,
} from '../src/labHelpers';
import type { ArqEvent, ArqResult, TcpEvent } from '../src/labTypes';

const tcpEvent = (timeMs: number, important: boolean): TcpEvent => ({ timeMs, kind: 'x', seq: 1, cwnd: 1, ssthresh: 64, phase: 'slowStart', important, key: 'sim.tcp.send', args: {} });
const arqEvent = (timeMs: number, important: boolean): ArqEvent => ({ timeMs, side: 'sender', kind: 'x', seq: 1, important, key: 'sim.arq.send', args: {} });
const arqResult = (protocol: ArqResult['protocol'], events: ArqEvent[]): ArqResult => ({ protocol, params: {} as ArqResult['params'], packets: [], events, stats: {} as ArqResult['stats'] });

describe('lab helpers', () => {
  it('keeps only important events when asked', () => {
    const events = [tcpEvent(1, false), tcpEvent(2, true), tcpEvent(3, false)];
    expect(tcpSteps(events, true).map((s) => s.timeMs)).toEqual([2]);
    expect(tcpSteps(events, false)).toHaveLength(3);
  });

  it('merges two protocols by time and labels the source', () => {
    const steps = arqSteps([arqResult('goBackN', [arqEvent(5, true), arqEvent(20, true)]), arqResult('selectiveRepeat', [arqEvent(5, true), arqEvent(10, true)])], true);
    expect(steps.map((s) => [s.timeMs, s.source])).toEqual([[5, 'goBackN'], [5, 'selectiveRepeat'], [10, 'selectiveRepeat'], [20, 'goBackN']]);
  });

  it('does not label the source when only one protocol runs', () => {
    expect(arqSteps([arqResult('stopAndWait', [arqEvent(1, true)])], true)[0]!.source).toBeUndefined();
  });

  it('clamps the step index', () => {
    expect(clampStep(-3, 5)).toBe(0);
    expect(clampStep(9, 5)).toBe(4);
    expect(clampStep(2, 0)).toBe(0);
  });

  it('shows how far a packet got at a time', () => {
    const p = { isAck: false, seq: 1, label: 'pkt1', sentMs: 10, arriveMs: 60, retransmission: false, outcome: 'delivered' };
    expect(packetProgress(p, 5)).toBeNull();
    expect(packetProgress(p, 35)!.fraction).toBeCloseTo(0.5);
    expect(packetProgress(p, 99)!.arrived).toBe(true);
    const lost = { ...p, arriveMs: null, outcome: 'lost' };
    expect(packetProgress(lost, 11)).toEqual({ fraction: LOST_FRACTION, arrived: false, lost: true });
  });

  it('builds scales and ticks', () => {
    expect(scale(0, 10, 0, 100)(5)).toBe(50);
    expect(scale(3, 3, 7, 9)(3)).toBe(7);
    expect(niceTicks(100)).toEqual([0, 20, 40, 60, 80, 100]);
    expect(niceTicks(0)).toEqual([0]);
  });

  it('formats times', () => {
    expect(formatMs(5)).toBe('5.0 ms');
    expect(formatMs(250)).toBe('250 ms');
    expect(formatMs(1500)).toBe('1.50 s');
    expect(formatMs(12_000)).toBe('12.0 s');
  });

  it('reads form fields inside their limits and as fractions for percents', () => {
    const loss = TCP_FIELDS.find((f) => f.key === 'lossRate')!;
    expect(readField('2,5', loss, 0)).toBeCloseTo(0.025);
    expect(readField('99', loss, 0)).toBeCloseTo(0.5);
    expect(readField('abc', loss, 0.1)).toBe(0.1);
    expect(readField('', loss, 0.1)).toBe(0.1);
    expect(readField('-4', ARQ_FIELDS.find((f) => f.key === 'segments')!, 12)).toBe(1);
    expect(toPercent(0.025)).toBe(2.5);
  });

  it('writes a scenario file that names the format and version', () => {
    const json = JSON.parse(scenarioJson({ kind: 'race', name: 'x', algorithm: 'reno', tcp: {} as never, arq: {} as never }));
    expect(json).toMatchObject({ format: 'pwscenario', version: 1, kind: 'race', name: 'x' });
  });

  it('makes safe file names', () => {
    expect(scenarioFileName({ kind: 'reno', name: 'Deney 1/2: kayıp' })).toBe('Deney_1_2_kayıp.pwscenario');
    expect(scenarioFileName({ kind: 'saw', name: '' })).toBe('saw.pwscenario');
  });
});
