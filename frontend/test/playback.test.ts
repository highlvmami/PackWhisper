import { describe, expect, it } from 'vitest';
import { Playback } from '../src/playback';

function clock() {
  let now = 0;
  return { now: () => now, advance: (ms: number) => { now += ms; } };
}

describe('playback (G2)', () => {
  it('follows live data until the user scrubs, then goes back to live', () => {
    const p = new Playback(clock().now);
    p.extend(1000);
    p.extend(5000);
    expect(p.position).toBe(5000);
    p.seek(2000);
    p.extend(6000);
    expect(p.position).toBe(2000);
    expect(p.following).toBe(false);
    p.goLive();
    expect(p.position).toBe(6000);
    p.extend(7000);
    expect(p.position).toBe(7000);
  });

  it('plays at the chosen speed and stops at the end', () => {
    const c = clock();
    const p = new Playback(c.now);
    p.extend(0 + 1);
    p.extend(10_001);
    p.seek(1);
    p.setSpeed(0.5);
    p.play();
    c.advance(2000);
    p.tick();
    expect(p.position).toBe(1001);
    p.setSpeed(2);
    c.advance(10_000);
    p.tick();
    expect(p.position).toBe(10_001);
    expect(p.playing).toBe(false);
  });

  it('play at the end restarts from the beginning', () => {
    const p = new Playback(clock().now);
    p.extend(100);
    p.extend(200);
    p.play();
    expect(p.position).toBe(100);
  });

  it('steps between moments', () => {
    const p = new Playback(clock().now);
    p.extend(100);
    p.extend(500);
    p.seek(100);
    const times = [100, 200, 300, 500];
    p.step(times, 1);
    expect(p.position).toBe(200);
    p.step(times, 1);
    expect(p.position).toBe(300);
    p.step(times, -1);
    expect(p.position).toBe(200);
    p.step(times, -1);
    p.step(times, -1);
    expect(p.position).toBe(100);
  });

  it('clamps seeking to the timeline', () => {
    const p = new Playback(clock().now);
    p.extend(100);
    p.extend(200);
    p.seekFraction(2);
    expect(p.position).toBe(200);
    p.seekFraction(0.5);
    expect(p.position).toBe(150);
    expect(p.fraction).toBeCloseTo(0.5);
  });
});
