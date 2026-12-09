// Capture alerts (stage 13): display-filter rules checked against every packet of a live capture.
// A rule raises one notice, then stays quiet for a cool-down so a chatty match does not flood the screen.
import { parseFilter, rowTarget, type FilterTarget } from './filter';
import type { PacketRow } from './types';

export interface AlertRule { name: string; filter: string; enabled: boolean }

export interface AlertHit { rule: string; packet: number; time: number; count: number }

/** Starting points offered in the editor; the filter text is what the user then edits. */
export const ALERT_TEMPLATES: readonly { id: string; filter: string }[] = [
  { id: 'plainHttp', filter: 'http' },
  { id: 'resets', filter: 'event:rst' },
  { id: 'ssh', filter: 'port:22' },
  { id: 'rdp', filter: 'port:3389' },
  { id: 'problems', filter: 'event:problem' },
];

export class AlertEngine {
  private tests: { name: string; test: (t: FilterTarget) => boolean; lastFired: number; suppressed: number }[] = [];
  invalid: string[] = [];

  constructor(rules: readonly AlertRule[], private readonly cooldownMs = 30_000, private readonly now: () => number = () => Date.now()) {
    this.setRules(rules);
  }

  setRules(rules: readonly AlertRule[]): void {
    this.tests = [];
    this.invalid = [];
    for (const r of rules) {
      if (!r.enabled) continue;
      const parsed = parseFilter(r.filter);
      if (!parsed.ok) { this.invalid.push(r.name); continue; }
      if (parsed.empty) continue;
      this.tests.push({ name: r.name, test: parsed.test, lastFired: -Infinity, suppressed: 0 });
    }
  }

  get active(): number { return this.tests.length; }

  /** Checks new rows; returns the alerts that fire now. `count` = matches since the previous notice of that rule. */
  check(rows: readonly PacketRow[], context: (row: PacketRow) => Parameters<typeof rowTarget>[1]): AlertHit[] {
    if (this.tests.length === 0) return [];
    const hits: AlertHit[] = [];
    for (const row of rows) {
      const target = rowTarget(row, context(row));
      for (const rule of this.tests) {
        if (!rule.test(target)) continue;
        const now = this.now();
        if (now - rule.lastFired < this.cooldownMs) { rule.suppressed++; continue; }
        hits.push({ rule: rule.name, packet: row.n, time: row.t, count: rule.suppressed + 1 });
        rule.lastFired = now;
        rule.suppressed = 0;
      }
    }

    return hits;
  }
}
