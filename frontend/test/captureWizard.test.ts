import { describe, expect, it } from 'vitest';
import { planCapture } from '../src/captureWizard';

describe('capture wizard', () => {
  it('turns the answers into a filter and a duration', () => {
    expect(planCapture({ goal: 'dns', device: '', minutes: 5 })).toEqual({ filter: 'port 53 or port 853', minutes: 5, error: null });
    expect(planCapture({ goal: 'everything', device: '', minutes: 0 }).filter).toBeNull();
    expect(planCapture({ goal: 'device', device: '192.168.1.20', minutes: 1 }).filter).toBe('host 192.168.1.20');
  });
  it('asks again when the device is missing or invalid, and ignores odd durations', () => {
    expect(planCapture({ goal: 'device', device: '', minutes: 1 }).error).toBe('device');
    expect(planCapture({ goal: 'device', device: 'a b;c', minutes: 1 }).error).toBe('device');
    expect(planCapture({ goal: 'web', device: '', minutes: 99 }).minutes).toBe(0);
  });
});
