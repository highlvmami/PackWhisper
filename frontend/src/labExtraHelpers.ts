// Pure helpers of laboratory II (K1-K6): the topology editor model, the DNS query list text, and step lists.
import type { DnsQuery, RouterLink, RouterNode } from './labExtraTypes';
import type { Step } from './labHelpers';

export const MAX_ROUTERS = 12;
export const MAX_COST = 15;

export interface Topology { nodes: RouterNode[]; links: RouterLink[] }

const sameLink = (l: RouterLink, a: string, b: string) => (l.a === a && l.b === b) || (l.a === b && l.b === a);

/** Next free router name: A, B, ... Z, then R27 and so on. */
export function nextRouterId(nodes: readonly RouterNode[]): string {
  const used = new Set(nodes.map((n) => n.id));
  for (let i = 0; i < 26; i++) {
    const id = String.fromCharCode(65 + i);
    if (!used.has(id)) return id;
  }
  let n = 27;
  while (used.has(`R${n}`)) n++;
  return `R${n}`;
}

export function addRouter(t: Topology, x: number, y: number): Topology {
  if (t.nodes.length >= MAX_ROUTERS) return t;
  return { ...t, nodes: [...t.nodes, { id: nextRouterId(t.nodes), x: Math.round(x), y: Math.round(y) }] };
}

export function moveRouter(t: Topology, id: string, x: number, y: number): Topology {
  return { ...t, nodes: t.nodes.map((n) => (n.id === id ? { ...n, x: Math.round(x), y: Math.round(y) } : n)) };
}

/** Removes a router and every link that touched it. */
export function removeRouter(t: Topology, id: string): Topology {
  if (t.nodes.length <= 2) return t;
  return { nodes: t.nodes.filter((n) => n.id !== id), links: t.links.filter((l) => l.a !== id && l.b !== id) };
}

/** Adds a link of cost 1; an existing link between the two routers or a link to itself changes nothing. */
export function addLink(t: Topology, a: string, b: string, cost = 1): Topology {
  if (a === b || t.links.some((l) => sameLink(l, a, b))) return t;
  return { ...t, links: [...t.links, { a, b, cost: clampCost(cost) }] };
}

export function removeLink(t: Topology, a: string, b: string): Topology {
  return { ...t, links: t.links.filter((l) => !sameLink(l, a, b)) };
}

export function setCost(t: Topology, a: string, b: string, cost: number): Topology {
  return { ...t, links: t.links.map((l) => (sameLink(l, a, b) ? { ...l, cost: clampCost(cost) } : l)) };
}

export const clampCost = (cost: number): number => Math.min(MAX_COST, Math.max(1, Math.round(Number.isFinite(cost) ? cost : 1)));

export const linkKey = (l: { a: string; b: string }): string => (l.a < l.b ? `${l.a}-${l.b}` : `${l.b}-${l.a}`);

/** The "break link" setting must still point at a link that exists. */
export function validBreak(t: Topology, a: string | null, b: string | null): [string | null, string | null] {
  return a && b && t.links.some((l) => sameLink(l, a, b)) ? [a, b] : [null, null];
}

/** One router's route as text: "B via A" or "unreachable". */
export function routeText(cost: number, next: string | null, infinity = 16): string {
  return cost >= infinity || !next ? '∞' : `${cost} (${next})`;
}

// ----- DNS query list -----

/** Text of the query box: one query per line, "seconds name [ttl]". */
export function formatDnsQueries(queries: readonly DnsQuery[]): string {
  return queries.map((q) => `${q.atS} ${q.name}${q.ttlS > 0 ? ` ${q.ttlS}` : ''}`).join('\n');
}

/** Reads the query box. Lines that do not make sense are skipped (the server checks the names again). */
export function parseDnsQueries(text: string): DnsQuery[] {
  const out: DnsQuery[] = [];
  for (const line of text.split(/\r?\n/)) {
    const m = /^\s*(\d+(?:[.,]\d+)?)\s+([^\s]+)(?:\s+(\d+))?\s*$/.exec(line);
    if (!m) continue;
    out.push({ atS: Number(m[1]!.replace(',', '.')), name: m[2]!.toLowerCase(), ttlS: m[3] ? Number(m[3]) : 0 });
  }
  return out.slice(0, 40);
}

// ----- steps -----

export interface LabStep extends Step { /** Free data an experiment attaches (the index of the thing to draw). */ index: number }

export function withIndex(steps: readonly Step[]): LabStep[] {
  return steps.map((s, i) => ({ ...s, index: i }));
}

/** Time chart helpers: x position of a tick inside [0, max]. */
export function percent(value: number, max: number): number {
  return max <= 0 ? 0 : Math.min(100, Math.max(0, (value / max) * 100));
}

/** Classic results the sweep chart compares against: S = G e^(-2G) for pure ALOHA, S = G e^(-G) for slotted ALOHA. */
export const theoryPure = (g: number): number => g * Math.exp(-2 * g);
export const theorySlotted = (g: number): number => g * Math.exp(-g);

/** The step that is current when time has reached `t`: the last one at or before it (null before the first). */
export function stepIndexAt(times: readonly number[], t: number): number | null {
  let found: number | null = null;
  for (let i = 0; i < times.length; i++) if (times[i]! <= t) found = i; else break;
  return found;
}
