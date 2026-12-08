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
//
// P5 — Wireshark-style expressions work too, and can be mixed with the words above:
//   ip.addr == 192.168.1.10       ip.src, ip.dst, ipv6.addr; CIDR: ip.addr == 10.0.0.0/8
//   tcp.port == 443               tcp.srcport, tcp.dstport, udp.port ...
//   tcp.flags.syn == 1            also .ack .fin .rst .psh .urg; bare `tcp.flags.syn` works too
//   frame.len > 1000              frame.number >= 50
//   dns.qry.name contains "goo"   http.host, tls.handshake.extensions_server_name, app.name
//   dns.qry.name matches "^a.*"   regular expression (case-insensitive)
//   ( ... )                       grouping;  ==  !=  >  <  >=  <=  contains  matches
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
  // P5 fields; absent for connection targets where a value has no meaning.
  src?: string;
  dst?: string;
  srcPort?: number;
  dstPort?: number;
  length?: number;
  number?: number;
  flags?: Set<string>;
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

// ---------- P5: expression parser ----------

type Tok =
  | { k: 'word'; v: string; raw: string }
  | { k: 'str'; v: string; raw: string }
  | { k: 'op'; v: string; raw: string }
  | { k: 'lp' | 'rp' | 'not' | 'and' | 'or'; raw: string };

const WORD_OPS: Record<string, string> = { eq: '==', ne: '!=', gt: '>', lt: '<', ge: '>=', le: '<=', contains: 'contains', matches: 'matches' };

function lex(text: string): Tok[] | { error: string; token: string } {
  const out: Tok[] = [];
  let i = 0;
  while (i < text.length) {
    const c = text[i];
    if (/\s/.test(c)) { i++; continue; }
    if (c === '(') { out.push({ k: 'lp', raw: c }); i++; continue; }
    if (c === ')') { out.push({ k: 'rp', raw: c }); i++; continue; }
    if (c === '"' || c === "'") {
      const end = text.indexOf(c, i + 1);
      if (end < 0) return { error: 'filter.errors.unclosedQuote', token: text.slice(i) };
      out.push({ k: 'str', v: text.slice(i + 1, end), raw: text.slice(i, end + 1) });
      i = end + 1;
      continue;
    }
    const two = text.slice(i, i + 2);
    if (two === '&&') { out.push({ k: 'and', raw: two }); i += 2; continue; }
    if (two === '||') { out.push({ k: 'or', raw: two }); i += 2; continue; }
    if (['==', '!=', '>=', '<='].includes(two)) { out.push({ k: 'op', v: two, raw: two }); i += 2; continue; }
    if (c === '>' || c === '<') { out.push({ k: 'op', v: c, raw: c }); i++; continue; }
    if (c === '!') { out.push({ k: 'not', raw: c }); i++; continue; }
    if (c === '=') return { error: 'filter.errors.badOperator', token: '=' };
    let j = i;
    while (j < text.length && !/[\s()"'&|!=<>]/.test(text[j])) j++;
    if (j === i) return { error: 'filter.errors.unknownWord', token: c };
    const word = text.slice(i, j);
    const lower = word.toLowerCase();
    if (lower === 'and') out.push({ k: 'and', raw: word });
    else if (lower === 'or') out.push({ k: 'or', raw: word });
    else if (lower === 'not') out.push({ k: 'not', raw: word });
    else if (WORD_OPS[lower]) out.push({ k: 'op', v: WORD_OPS[lower], raw: word });
    else out.push({ k: 'word', v: word, raw: word });
    i = j;
  }
  return out;
}

type Fail = { ok: false; error: string; token: string };

/** Field name → values of the target (empty array: the packet has no such field). */
type Accessor = (t: FilterTarget) => (string | number)[];

const FLAG_NAMES = ['syn', 'ack', 'fin', 'rst', 'psh', 'urg'];

function portsOf(t: FilterTarget, proto: string): number[] {
  return t.protocols.has(proto) ? t.ports : [];
}

const FIELDS: Record<string, Accessor> = {
  'ip.addr': (t) => (t.protocols.has('ipv4') ? t.addresses : []),
  'ip.src': (t) => (t.protocols.has('ipv4') && t.src ? [t.src] : []),
  'ip.dst': (t) => (t.protocols.has('ipv4') && t.dst ? [t.dst] : []),
  'ipv6.addr': (t) => (t.protocols.has('ipv6') ? t.addresses : []),
  'ipv6.src': (t) => (t.protocols.has('ipv6') && t.src ? [t.src] : []),
  'ipv6.dst': (t) => (t.protocols.has('ipv6') && t.dst ? [t.dst] : []),
  'tcp.port': (t) => portsOf(t, 'tcp'),
  'tcp.srcport': (t) => (t.protocols.has('tcp') && t.srcPort !== undefined ? [t.srcPort] : []),
  'tcp.dstport': (t) => (t.protocols.has('tcp') && t.dstPort !== undefined ? [t.dstPort] : []),
  'udp.port': (t) => portsOf(t, 'udp'),
  'udp.srcport': (t) => (t.protocols.has('udp') && t.srcPort !== undefined ? [t.srcPort] : []),
  'udp.dstport': (t) => (t.protocols.has('udp') && t.dstPort !== undefined ? [t.dstPort] : []),
  'frame.len': (t) => (t.length !== undefined ? [t.length] : []),
  'frame.number': (t) => (t.number !== undefined ? [t.number] : []),
  'dns.qry.name': (t) => (t.protocols.has('dns') ? t.domains : []),
  'http.host': (t) => (t.protocols.has('http') ? t.domains : []),
  'tls.handshake.extensions_server_name': (t) => (t.protocols.has('tls') ? t.domains : []),
  'host.name': (t) => t.domains,
  'app.name': (t) => (t.app !== null ? [t.app] : []),
};
for (const flag of FLAG_NAMES) {
  FIELDS[`tcp.flags.${flag}`] = (t) => (t.flags && t.protocols.has('tcp') ? [t.flags.has(flag.toUpperCase()) ? 1 : 0] : []);
}

/** Names offered by the filter box as suggestions. */
export const FILTER_FIELDS: readonly string[] = Object.keys(FIELDS);

function ipv4ToNumber(text: string): number | null {
  const m = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/.exec(text);
  if (!m) return null;
  const parts = m.slice(1).map(Number);
  if (parts.some((p) => p > 255)) return null;
  return ((parts[0] << 24) | (parts[1] << 16) | (parts[2] << 8) | parts[3]) >>> 0;
}

/** "10.0.0.0/8" → test function; null when the text is not a CIDR block. */
function cidrTest(text: string): ((address: string) => boolean) | null {
  const m = /^([\d.]+)\/(\d{1,2})$/.exec(text);
  if (!m) return null;
  const base = ipv4ToNumber(m[1]);
  const bits = Number(m[2]);
  if (base === null || bits > 32) return null;
  const mask = bits === 0 ? 0 : (0xffffffff << (32 - bits)) >>> 0;
  return (address) => {
    const n = ipv4ToNumber(address);
    return n !== null && ((n & mask) >>> 0) === ((base & mask) >>> 0);
  };
}

function compare(field: string, op: string, value: string): { ok: true; test: Predicate } | { ok: false; error: string } {
  const get = FIELDS[field];
  if (op === 'contains') {
    const needle = value.toLowerCase();
    return { ok: true, test: (t) => get(t).some((v) => String(v).toLowerCase().includes(needle)) };
  }
  if (op === 'matches') {
    let re: RegExp;
    try { re = new RegExp(value, 'i'); } catch { return { ok: false, error: 'filter.errors.badRegex' }; }
    return { ok: true, test: (t) => get(t).some((v) => re.test(String(v))) };
  }
  const numeric = Number(value);
  const isNumber = value.trim() !== '' && Number.isFinite(numeric);
  const cidr = cidrTest(value);
  const one = (v: string | number): number | null => {
    // -1: less, 0: equal, 1: greater, null: not comparable
    if (cidr) return typeof v === 'string' && cidr(v) ? 0 : 1;
    if (typeof v === 'number') return isNumber ? Math.sign(v - numeric) : null;
    if (isNumber && /^\d+$/.test(v)) return Math.sign(Number(v) - numeric);
    const a = v.toLowerCase();
    const b = value.toLowerCase();
    return a === b ? 0 : a < b ? -1 : 1;
  };
  if (op === '==') return { ok: true, test: (t) => get(t).some((v) => one(v) === 0) };
  // Wireshark: != means "no value equals", not "some value differs".
  if (op === '!=') return { ok: true, test: (t) => { const v = get(t); return v.length > 0 && v.every((x) => one(x) !== 0); } };
  const ordered = (cmp: (c: number) => boolean) => (t: FilterTarget) => get(t).some((v) => { const c = one(v); return c !== null && !cidr && cmp(c); });
  if (!isNumber && !cidr && !FIELD_IS_TEXT.has(field)) return { ok: false, error: 'filter.errors.badValue' };
  switch (op) {
    case '>': return { ok: true, test: ordered((c) => c > 0) };
    case '<': return { ok: true, test: ordered((c) => c < 0) };
    case '>=': return { ok: true, test: ordered((c) => c >= 0) };
    default: return { ok: true, test: ordered((c) => c <= 0) };
  }
}

const FIELD_IS_TEXT = new Set(['dns.qry.name', 'http.host', 'tls.handshake.extensions_server_name', 'host.name', 'app.name']);

export function parseFilter(text: string): ParsedFilter {
  const source = text.trim();
  if (!source) return { ok: true, empty: true, test: () => true };
  const lexed = lex(source);
  if (!Array.isArray(lexed)) return { ok: false, ...lexed };
  const tokens = lexed;
  let pos = 0;

  const fail = (error: string, token: string): Fail => ({ ok: false, error, token });
  const isFail = (x: Predicate | Fail): x is Fail => typeof x !== 'function';

  const parseOr = (): Predicate | Fail => {
    const parts: Predicate[] = [];
    for (;;) {
      const next = parseAnd();
      if (isFail(next)) return next;
      parts.push(next);
      if (tokens[pos]?.k !== 'or') break;
      pos++;
      if (pos >= tokens.length || tokens[pos].k === 'rp') return fail('filter.errors.dangling', tokens[pos - 1].raw);
    }
    return parts.length === 1 ? parts[0] : (t) => parts.some((p) => p(t));
  };

  const parseAnd = (): Predicate | Fail => {
    const parts: Predicate[] = [];
    for (;;) {
      const first = parseNot();
      if (isFail(first)) return first;
      parts.push(first);
      // "a b", "a and b", "a && b" all mean AND.
      while (tokens[pos]?.k === 'and') {
        pos++;
        if (pos >= tokens.length || tokens[pos].k === 'rp' || tokens[pos].k === 'or') return fail('filter.errors.dangling', tokens[pos - 1].raw);
      }
      const k = tokens[pos]?.k;
      if (pos >= tokens.length || k === 'or' || k === 'rp') break;
    }
    return parts.length === 1 ? parts[0] : (t) => parts.every((p) => p(t));
  };

  const parseNot = (): Predicate | Fail => {
    if (tokens[pos]?.k === 'not') {
      pos++;
      if (pos >= tokens.length) return fail('filter.errors.dangling', tokens[pos - 1].raw);
      const inner = parseNot();
      if (isFail(inner)) return inner;
      return (t) => !inner(t);
    }
    return parsePrimary();
  };

  const parsePrimary = (): Predicate | Fail => {
    const tok = tokens[pos];
    if (!tok) return fail('filter.errors.dangling', tokens[pos - 1]?.raw ?? '');
    if (tok.k === 'lp') {
      pos++;
      const inner = parseOr();
      if (isFail(inner)) return inner;
      if (tokens[pos]?.k !== 'rp') return fail('filter.errors.unbalanced', '(');
      pos++;
      return inner;
    }
    if (tok.k === 'rp') return fail('filter.errors.unbalanced', ')');
    if (tok.k !== 'word') return fail(tok.k === 'op' ? 'filter.errors.badOperator' : 'filter.errors.dangling', tok.raw);
    pos++;
    const name = tok.v.toLowerCase();
    const op = tokens[pos];
    if (op?.k === 'op') {
      if (!FIELDS[name]) return fail('filter.errors.unknownField', tok.raw);
      pos++;
      const value = tokens[pos];
      if (!value || (value.k !== 'word' && value.k !== 'str')) return fail('filter.errors.missingValue', op.raw);
      pos++;
      const result = compare(name, op.v, value.v);
      return result.ok ? result.test : fail(result.error, value.raw);
    }
    // A bare field name: "tcp.flags.syn" (flag set) or "dns.qry.name" (field present).
    if (FIELDS[name]) {
      const get = FIELDS[name];
      return name.startsWith('tcp.flags.') ? (t) => get(t)[0] === 1 : (t) => get(t).length > 0;
    }
    const term = parseTerm(name);
    return term.ok ? term.test : fail(term.error, tok.raw);
  };

  const result = parseOr();
  if (isFail(result)) return result;
  if (pos < tokens.length) return fail(tokens[pos].k === 'rp' ? 'filter.errors.unbalanced' : 'filter.errors.dangling', tokens[pos].raw);
  return { ok: true, empty: false, test: result };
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
    src: row.src, dst: row.dst,
    srcPort: typeof row.srcPort === 'number' ? row.srcPort : undefined,
    dstPort: typeof row.dstPort === 'number' ? row.dstPort : undefined,
    length: row.len, number: row.n, flags: new Set(row.flags ?? []),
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
    src: c.client.address,
    dst: c.server.address,
    srcPort: c.client.port,
    dstPort: c.server.port,
  };
}
