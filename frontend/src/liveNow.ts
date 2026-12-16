// "What is happening now" strip for live capture: the busiest application (or server)
// over the last few seconds and the latest problem event, built from data already in memory.
import type { ConnectionInfo, NetEventDto } from './types';

export interface Talker {
  name: string;
  bytes: number;
}

export interface LiveNow {
  talker: Talker | null;
  /** Bytes per second summed over all connections in the window. */
  bytesPerSecond: number;
  problem: NetEventDto | null;
}

const PROBLEM = /retrans|reset|timeout|zerowindow|zero_window|dup|loss|fail|error|refused|unreach/i;

export function isProblemKind(kind: string): boolean {
  return PROBLEM.test(kind);
}

/** Total bytes per connection key, used as the baseline for the next window. */
export function byteSnapshot(connections: Iterable<ConnectionInfo>): Map<string, number> {
  const out = new Map<string, number>();
  for (const c of connections) out.set(c.key, c.bytesFromClient + c.bytesFromServer);
  return out;
}

/**
 * Compares the current connections with a snapshot taken `seconds` ago. Connections are grouped by
 * application name, or by server when the application is unknown.
 */
export function liveNow(
  connections: Iterable<ConnectionInfo>,
  previous: ReadonlyMap<string, number>,
  seconds: number,
  events: Iterable<NetEventDto> = [],
  sinceSeq = 0,
): LiveNow {
  const groups = new Map<string, number>();
  let total = 0;
  for (const c of connections) {
    const delta = c.bytesFromClient + c.bytesFromServer - (previous.get(c.key) ?? 0);
    if (delta <= 0) continue;
    total += delta;
    const name = c.app ?? c.domain ?? c.tlsServerName ?? c.server.address;
    groups.set(name, (groups.get(name) ?? 0) + delta);
  }
  let talker: Talker | null = null;
  for (const [name, bytes] of groups) if (!talker || bytes > talker.bytes) talker = { name, bytes };
  let problem: NetEventDto | null = null;
  for (const e of events) {
    if (e.seq > sinceSeq && isProblemKind(e.kind) && (!problem || e.seq > problem.seq)) problem = e;
  }
  return { talker, bytesPerSecond: seconds > 0 ? total / seconds : 0, problem };
}
