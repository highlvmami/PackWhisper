// Item 19: three questions (what, where, how long) become a capture filter and an automatic stop time.
import { buildBpf } from './bpfBuilder';

export type WizardGoal = 'everything' | 'web' | 'dns' | 'device' | 'quiet';

export interface WizardAnswers { goal: WizardGoal; device: string; minutes: number }
export interface WizardPlan { filter: string | null; minutes: number; error: 'device' | null }

export const WIZARD_GOALS: readonly WizardGoal[] = ['everything', 'web', 'dns', 'device', 'quiet'];
export const WIZARD_MINUTES: readonly number[] = [1, 5, 15, 0];

export function planCapture(a: WizardAnswers): WizardPlan {
  const minutes = WIZARD_MINUTES.includes(a.minutes) ? a.minutes : 0;
  switch (a.goal) {
    case 'web': return { filter: 'tcp port 80 or tcp port 443 or udp port 443', minutes, error: null };
    case 'dns': return { filter: 'port 53 or port 853', minutes, error: null };
    case 'quiet': return { filter: 'not (arp or port 5353 or port 1900 or port 137 or port 138)', minutes, error: null };
    case 'device': {
      const r = buildBpf({ protocol: '', direction: '', host: a.device, net: '', port: '', not: false });
      return r.error || !r.expression ? { filter: null, minutes, error: 'device' } : { filter: r.expression, minutes, error: null };
    }
    default: return { filter: null, minutes, error: null };
  }
}
