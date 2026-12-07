// G1 — display filter. Separate from the capture filter (A4, BPF): this one only hides
// things in the UI and can be changed at any time without losing packets.
//
// Syntax (case-insensitive):
//   dns  tcp  udp  tls  quic  http  arp  icmp  dhcp  ipv4  ipv6   protocol
//   port:443                      source or destination port
//   host:google.com               domain (substring) or IP address (prefix)
//   ip:192.168.1.10               IP address (prefix)
//   app:chrome                    application (A5; unknown apps never match)
//   event:retransmission          analysis notes / events: retransmission, fastretransmission,
//                                 outoforder, dupack, zerowindow, windowupdate, rst, syn, fin, problem
//   bookmark                      bookmarked packets / connections (G4)
//   !term   not term              negation
//   a b   a and b   a && b        all must match
//   a or b   a || b               either side
import type { ConnectionInfo, PacketRow } from './types';

/** Everything a filter can look at, built from a packet row or a connection. */
export interface FilterTarget {
  protocols: Set<string>;
  addresses: string[];
  ports: number[];
  domains: string[];
  app: string | null;
  events: Set<string>;
  bookmarked?: boolean;
}

/** What a packet row can't know by itself: its connection's application and the bookmarks. */
export interface RowContext {
  app?: string | null;
  bookmarked?: boolean;
}

type Predicate = (t: FilterTarget) => boolean;

export type ParsedFilter =
  | { ok: true; empty: boolean; test: Predicate }
  | { ok: false; error: string; token: string };

const PROTOCOLS = new Set(['dns', 'tcp', 'udp', 'tls', 'quic', 'http', 'arp', 'icmp', 'icmpv6', 'dhcp', 'ipv4', 'ipv6']);
const EVENTS = new Set(['retransmission', 'fastretransmission', 'outoforder', 'dupack', 'zerowindow', 'windowupdate', 'lostsegment', 'keepalive', 'rst', 'syn', 'fin', 'problem']);
const EVENT_ALIASES: Record<string, string> = {
  retrans: 'retransmission', reset: 'rst', duplicateack: 'dupack', 'dup-ack': 'dupack', ooo: 'outoforder',
};
const KEYS = new Set(['port', 'host', 'ip', 'app', 'event', 'kind', 'proto']);

export const PRESET_FILTERS = [
  { id: 'dns', filter: 'dns' },
  { id: 'web', filter: 'port:80 or port:443' },
  { id: 'tls', filter: 'tls or quic' },
  { id: 'problems', filter: 'event:problem' },
  { id: 'handshakes', filter: 'event:syn' },
  { id: 'bookmarks', filter: 'bookmark' },
] as const;

export function parseFilter(text: string): ParsedFilter {
  const source = text.trim();
  if (!source) return { ok: true, empty: true, test: () => true };

  // Tokens: words, "!" and the "||" / "&&" operators.
  const tokens = source.replace(/\|\|/g, ' or ').replace(/&&/g, ' and ').replace(/!/g, ' ! ').split(/\s+/).filter(Boolean);
  const alternatives: Predicate[][] = [[]];
  let negate = false;
  for (const raw of tokens) {
    const token = raw.toLowerCase();
    if (token === 'or') {
      if (alternatives[alternatives.length - 1].length === 0) return { ok: false, error: 'filter.errors.dangling', token: raw };
      alternatives.push([]);
      continue;
    }
    if (token === 'and') continue;
    if (token === '!' || token === 'not') {
      negate = !negate;
      continue;
    }
    const term = parseTerm(token);
    if (!term.ok) return { ok: false, error: term.error, token: raw };
    const test = term.test;
    alternatives[alternatives.length - 1].push(negate ? (t) => !test(t) : test);
    negate = false;
  }
  if (negate || alternatives[alternatives.length - 1].length === 0) {
    return { ok: false, error: 'filter.errors.dangling', token: tokens[tokens.length - 1] ?? '' };
  }
  return { ok: true, empty: false, test: (t) => alternatives.some((all) => all.every((p) => p(t))) };
}

function parseTerm(token: string): { ok: true; test: Predicate } | { ok: false; error: string } {
  const colon = token.indexOf(':');
  if (colon < 0) {
    if (PROTOCOLS.has(token)) return { ok: true, test: (t) => t.protocols.has(token) };
    if (token === 'bookmark' || token === 'bookmarked' || token === 'yerisareti') return { ok: true, test: (t) => !!t.bookmarked };
    if (EVENTS.has(token) || EVENT_ALIASES[token]) return parseTerm(`event:${token}`);
    return { ok: false, error: 'filter.errors.unknownWord' };
  }
  const key = token.slice(0, colon);
  const value = token.slice(colon + 1);
  if (!KEYS.has(key)) return { ok: false, error: 'filter.errors.unknownKey' };
  if (!value) return { ok: false, error: 'filter.errors.missingValue' };
  switch (key) {
    case 'proto':
      return { ok: true, test: (t) => t.protocols.has(value) };
    case 'port': {
      const port = Number(value);
      if (!Number.isInteger(port) || port < 0 || port > 65535) return { ok: false, error: 'filter.errors.badPort' };
      return { ok: true, test: (t) => t.ports.includes(port) };
    }
    case 'ip':
      return { ok: true, test: (t) => t.addresses.some((a) => a.toLowerCase().startsWith(value)) };
    case 'host':
      return {
        ok: true,
        test: (t) => t.domains.some((d) => d.toLowerCase().includes(value)) || t.addresses.some((a) => a.toLowerCase().startsWith(value)),
      };
    case 'app':
      return { ok: true, test: (t) => t.app !== null && t.app.toLowerCase().includes(value) };
    default: {
      const name = EVENT_ALIASES[value] ?? value;
      if (!EVENTS.has(name)) return { ok: false, error: 'filter.errors.unknownEvent' };
      return { ok: true, test: (t) => t.events.has(name) };
    }
  }
}

const UDP_PROTOCOLS = new Set(['UDP', 'DNS', 'QUIC', 'DHCP']);
const PROBLEM_NOTES = new Set(['retransmission', 'fastretransmission', 'outoforder', 'dupack', 'zerowindow', 'lostsegment']);

/** Note key "tcp.dupAck#2" → event name "dupack". */
function noteEvent(note: string): string {
  return note.split('#')[0].replace(/^tcp\./, '').toLowerCase();
}

export function rowTarget(row: PacketRow, context: RowContext = {}): FilterTarget {
  const protocols = new Set<string>([row.proto.toLowerCase()]);
  if (row.flags) protocols.add('tcp');
  else if (UDP_PROTOCOLS.has(row.proto)) protocols.add('udp');
  if (row.proto === 'TLS' || row.proto === 'HTTP') protocols.add('tcp');
  if (row.proto === 'ICMPv6') protocols.add('icmp');
  if (row.proto !== 'ARP') protocols.add(row.src.includes(':') ? 'ipv6' : 'ipv4');
  const events = new Set<string>();
  for (const note of row.notes ?? []) {
    const name = noteEvent(note);
    events.add(name);
    if (PROBLEM_NOTES.has(name)) events.add('problem');
  }
  for (const flag of row.flags ?? []) {
    if (flag === 'RST') { events.add('rst'); events.add('problem'); }
    if (flag === 'SYN') events.add('syn');
    if (flag === 'FIN') events.add('fin');
  }
  const ports = [row.srcPort, row.dstPort].filter((p): p is number => typeof p === 'number');
  return {
    protocols, addresses: [row.src, row.dst], ports, domains: row.domain ? [row.domain] : [],
    app: context.app ?? null, events, bookmarked: context.bookmarked ?? false,
  };
}

export function connectionTarget(c: ConnectionInfo, bookmarked = false): FilterTarget {
  const protocols = new Set<string>([c.transport.toLowerCase(), ...c.protocols.map((p) => p.toLowerCase())]);
  protocols.add(c.client.address.includes(':') ? 'ipv6' : 'ipv4');
  const events = new Set<string>();
  if ((c.retransmissions ?? 0) > 0) { events.add('retransmission'); events.add('problem'); }
  if ((c.duplicateAcks ?? 0) > 0) { events.add('dupack'); events.add('problem'); }
  if (c.reset) { events.add('rst'); events.add('problem'); }
  if (c.transport === 'tcp' && !c.midStream) events.add('syn');
  if (c.closed && !c.reset) events.add('fin');
  const domains = [c.domain, c.tlsServerName].filter((d): d is string => !!d);
  return {
    protocols,
    addresses: [c.client.address, c.server.address],
    ports: [c.client.port, c.server.port],
    domains,
    app: c.app ?? null,
    events,
    bookmarked,
  };
}
