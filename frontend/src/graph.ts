// C6 — model of the connection graph: this computer in the middle, applications around it,
// servers on the outside. Pure data; the force layout lives in the view.
import type { ConnectionInfo } from './types';

export type NodeKind = 'self' | 'app' | 'server';

export interface GraphNode {
  id: string;
  kind: NodeKind;
  label: string;
  /** Total bytes through the node (drives its size). */
  bytes: number;
  connections: number;
  /** Servers: the country code when the geo data knows it. */
  country?: string | null;
}

export interface GraphLink {
  source: string;
  target: string;
  bytes: number;
}

export interface Graph {
  nodes: GraphNode[];
  links: GraphLink[];
  /** Servers left out because only the `maxServers` busiest are drawn. */
  hiddenServers: number;
}

export const SELF_ID = 'self';

/** Name shown for a server node: domain when known, otherwise the address. */
export function serverLabel(c: ConnectionInfo): string {
  return c.tlsServerName ?? c.domain ?? c.server.address;
}

/** Groups "a.cdn.example.com" and "b.cdn.example.com" under "example.com" (last two labels). */
export function baseName(label: string): string {
  if (/^[\d.]+$/.test(label) || label.includes(':')) return label;
  const parts = label.split('.');
  return parts.length <= 2 ? label : parts.slice(-2).join('.');
}

export function buildGraph(
  connections: readonly ConnectionInfo[],
  options: { selfLabel: string; unknownApp: string; maxServers?: number; countryOf?: (address: string) => string | null } ,
): Graph {
  const nodes = new Map<string, GraphNode>();
  const links = new Map<string, GraphLink>();
  const self: GraphNode = { id: SELF_ID, kind: 'self', label: options.selfLabel, bytes: 0, connections: 0 };
  nodes.set(SELF_ID, self);

  const servers = new Map<string, { label: string; bytes: number; connections: number; country: string | null; perApp: Map<string, number> }>();
  const apps = new Map<string, { bytes: number; connections: number }>();

  for (const c of connections) {
    if (c.transport !== 'tcp' && c.transport !== 'udp') continue;
    const bytes = c.bytesFromClient + c.bytesFromServer;
    const app = c.app ?? options.unknownApp;
    const label = baseName(serverLabel(c));
    const s = servers.get(label) ?? { label, bytes: 0, connections: 0, country: options.countryOf?.(c.server.address) ?? null, perApp: new Map() };
    s.bytes += bytes;
    s.connections++;
    s.perApp.set(app, (s.perApp.get(app) ?? 0) + bytes);
    servers.set(label, s);
    const a = apps.get(app) ?? { bytes: 0, connections: 0 };
    a.bytes += bytes;
    a.connections++;
    apps.set(app, a);
  }

  const maxServers = options.maxServers ?? 60;
  const ranked = [...servers.values()].sort((x, y) => y.bytes - x.bytes);
  const shown = ranked.slice(0, maxServers);
  const visibleApps = new Set<string>();
  for (const s of shown) {
    nodes.set(`srv:${s.label}`, { id: `srv:${s.label}`, kind: 'server', label: s.label, bytes: s.bytes, connections: s.connections, country: s.country });
    for (const [app, bytes] of s.perApp) {
      visibleApps.add(app);
      const key = `${app}→${s.label}`;
      links.set(key, { source: `app:${app}`, target: `srv:${s.label}`, bytes: (links.get(key)?.bytes ?? 0) + bytes });
    }
  }
  for (const [name, a] of apps) {
    if (!visibleApps.has(name)) continue;
    nodes.set(`app:${name}`, { id: `app:${name}`, kind: 'app', label: name, bytes: a.bytes, connections: a.connections });
    links.set(`self→${name}`, { source: SELF_ID, target: `app:${name}`, bytes: a.bytes });
    self.bytes += a.bytes;
    self.connections += a.connections;
  }
  return { nodes: [...nodes.values()], links: [...links.values()], hiddenServers: Math.max(0, ranked.length - shown.length) };
}
