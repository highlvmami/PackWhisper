// Client-side state of the current session: connections, NetEvents per connection and the
// packet times for the timeline. Fed by the 50 ms SignalR batches (H1); bounded so a long
// capture cannot exhaust the WebView's memory.
import type { ConnectionInfo, NetEventDto, PacketRow } from './types';

const MAX_EVENTS_PER_CONNECTION = 20_000;
const MAX_PACKET_TIMES = 200_000;

export class SessionStore {
  sessionId: string | null = null;
  readonly connections = new Map<string, ConnectionInfo>();
  readonly events = new Map<string, NetEventDto[]>();
  /** Times of the packets the UI received (sorted), for the timeline histogram and stepping. */
  packetTimes: number[] = [];
  skippedRows = 0;
  skippedEvents = 0;
  private readonly listeners = new Set<(what: 'connections' | 'events' | 'packets' | 'reset') => void>();

  onChange(listener: (what: 'connections' | 'events' | 'packets' | 'reset') => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  reset(sessionId: string | null): void {
    this.sessionId = sessionId;
    this.connections.clear();
    this.events.clear();
    this.packetTimes = [];
    this.skippedRows = this.skippedEvents = 0;
    this.emit('reset');
  }

  addRows(rows: readonly PacketRow[], skipped = 0): void {
    this.skippedRows += skipped;
    for (const r of rows) this.packetTimes.push(r.t);
    if (this.packetTimes.length > MAX_PACKET_TIMES) this.packetTimes.splice(0, this.packetTimes.length - MAX_PACKET_TIMES);
    if (rows.length) this.emit('packets');
  }

  addEvents(events: readonly NetEventDto[], skipped = 0): void {
    this.skippedEvents += skipped;
    for (const e of events) {
      if (!e.connection) continue;
      let list = this.events.get(e.connection);
      if (!list) this.events.set(e.connection, (list = []));
      // Events of a connection may also have been loaded over REST: keep sequence order, no duplicates.
      if (list.length === 0 || list[list.length - 1].seq < e.seq) list.push(e);
      if (list.length > MAX_EVENTS_PER_CONNECTION) list.splice(0, list.length - MAX_EVENTS_PER_CONNECTION);
    }
    if (events.length) this.emit('events');
  }

  /** Replaces a connection's events with the full list from the server (live batches may be sampled). */
  setConnectionEvents(key: string, events: NetEventDto[]): void {
    const live = this.events.get(key) ?? [];
    const lastSeq = events.length ? events[events.length - 1].seq : -1;
    this.events.set(key, [...events, ...live.filter((e) => e.seq > lastSeq)]);
    this.emit('events');
  }

  upsertConnections(connections: readonly ConnectionInfo[]): void {
    for (const c of connections) this.connections.set(c.key, c);
    if (connections.length) this.emit('connections');
  }

  private emit(what: 'connections' | 'events' | 'packets' | 'reset'): void {
    this.listeners.forEach((l) => l(what));
  }
}
