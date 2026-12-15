// P9 — row colouring rules, like Wireshark's "Coloring Rules": an ordered list of display
// filters (G1 syntax); the first enabled rule that matches gives the row its colour.
import { parseFilter, type FilterTarget } from './filter';

export interface ColoringRule {
  name: string;
  filter: string;
  color: string;
  enabled: boolean;
}

/** Defaults chosen to read well on both themes (they are drawn as a translucent tint). */
export const DEFAULT_RULES: readonly ColoringRule[] = [
  { name: 'bookmarks', filter: 'bookmark', color: '#fbbf24', enabled: true },
  { name: 'reset', filter: 'event:rst', color: '#ef4444', enabled: true },
  { name: 'problems', filter: 'event:problem', color: '#f97316', enabled: true },
  { name: 'handshake', filter: 'event:syn or event:fin', color: '#6366f1', enabled: true },
  { name: 'dns', filter: 'dns', color: '#eab308', enabled: true },
  { name: 'tls', filter: 'tls or quic', color: '#06b6d4', enabled: true },
  { name: 'http', filter: 'http', color: '#22c55e', enabled: true },
  { name: 'arp', filter: 'arp or dhcp', color: '#a855f7', enabled: true },
  { name: 'icmp', filter: 'icmp', color: '#ec4899', enabled: true },
];

export interface CompiledRules {
  /** Colour of the first matching rule, or null. */
  colorOf: (target: FilterTarget) => string | null;
  /** Rules whose filter does not parse (shown in the editor). */
  invalid: string[];
}

export function compileRules(rules: readonly ColoringRule[]): CompiledRules {
  const tests: { color: string; test: (t: FilterTarget) => boolean }[] = [];
  const invalid: string[] = [];
  for (const r of rules) {
    if (!r.enabled) continue;
    const parsed = parseFilter(r.filter);
    if (!parsed.ok) { invalid.push(r.name); continue; }
    if (parsed.empty) continue;
    tests.push({ color: r.color, test: parsed.test });
  }
  return {
    colorOf: (target) => tests.find((x) => x.test(target))?.color ?? null,
    invalid,
  };
}

/** "#rrggbb" only: colours end up in a style attribute. */
export function safeColor(color: string): string | null {
  return /^#[0-9a-f]{6}$/i.test(color) ? color.toLowerCase() : null;
}

/** Colour rules as a small file (item 22) and back; anything that is not a rule is dropped. */
export function rulesToFile(rules: readonly ColoringRule[]): string {
  return JSON.stringify({ format: 'packwhisper-colour-rules', version: 1, rules }, null, 2);
}

export function rulesFromFile(text: string): ColoringRule[] | null {
  try {
    const data = JSON.parse(text) as { format?: string; rules?: unknown };
    if (data.format !== 'packwhisper-colour-rules' || !Array.isArray(data.rules)) return null;
    const out: ColoringRule[] = [];
    for (const r of data.rules.slice(0, 100) as Partial<ColoringRule>[]) {
      const color = typeof r.color === 'string' ? safeColor(r.color) : null;
      if (typeof r.name !== 'string' || typeof r.filter !== 'string' || !color) continue;
      out.push({ name: r.name.slice(0, 60), filter: r.filter.slice(0, 500), color, enabled: r.enabled !== false });
    }
    return out;
  } catch { return null; }
}
