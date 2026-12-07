// C1 — builds the arrows of the textbook-style sequence diagram from a connection's NetEvents.
// One arrow per packet. Every packet produces one "main" event (TCP segment, DNS message,
// datagram ...) plus optional extras (handshake complete, RTT sample, TLS hello ...); the
// extras become additional labels on the same arrow.
import type { ConnectionInfo, NetEventDto } from './types';

/** Colours of the spec: handshake blue, data grey, ACK green, retransmission orange,
 *  loss/RST red, FIN purple, DNS yellow, TLS cyan. */
export type ArrowCategory = 'handshake' | 'data' | 'ack' | 'retransmission' | 'reset' | 'fin' | 'dns' | 'tls' | 'other';

export interface Arrow {
  /** First packet number of the arrow (or of the summarised run). */
  packet: number;
  t: number;
  fromClient: boolean;
  category: ArrowCategory;
  /** Label parts; translated by the view: { key } for i18n keys, { text } for literal text. */
  label: LabelPart[];
  /** NetEvent kinds on this packet (main first). */
  kinds: string[];
  events: NetEventDto[];
  /** Set when several plain data/ACK segments were summarised into one arrow. */
  summary?: { count: number; bytes: number; packets: number[]; lastT: number; id: string };
}

export type LabelPart = { key: string; args?: Record<string, string | number> } | { text: string };

const TCP_MAIN = new Set([
  'TcpSyn', 'TcpSynAck', 'TcpData', 'TcpAck', 'TcpDuplicateAck', 'TcpRetransmission', 'TcpFastRetransmission',
  'TcpOutOfOrder', 'TcpWindowUpdate', 'TcpFin', 'TcpReset',
]);
const FROM_CLIENT = new Set(['DnsQuery', 'HttpRequest', 'TlsClientHello', 'DhcpDiscover', 'DhcpRequest', 'ArpRequest', 'IcmpEchoRequest']);
const FROM_SERVER = new Set(['DnsResponse', 'HttpResponse', 'TlsServerHello', 'DhcpOffer', 'DhcpAck', 'ArpReply', 'IcmpEchoReply']);

export function buildArrows(events: readonly NetEventDto[], connection?: Pick<ConnectionInfo, 'client'> | null): Arrow[] {
  const byPacket = new Map<number, NetEventDto[]>();
  const order: number[] = [];
  for (const e of events) {
    const n = e.packets[0];
    if (n === undefined) continue;
    let list = byPacket.get(n);
    if (!list) {
      byPacket.set(n, (list = []));
      order.push(n);
    }
    list.push(e);
  }
  order.sort((a, b) => a - b);
  return order.map((n) => toArrow(n, byPacket.get(n)!, connection ?? null));
}

function toArrow(packet: number, events: NetEventDto[], connection: Pick<ConnectionInfo, 'client'> | null): Arrow {
  const main = events.find((e) => TCP_MAIN.has(e.kind)) ?? events.find((e) => e.kind !== 'RttSample') ?? events[0];
  const kinds = [main.kind, ...events.filter((e) => e !== main).map((e) => e.kind)];
  const label: LabelPart[] = [];
  let category: ArrowCategory = 'other';
  const d = main.details;

  if (TCP_MAIN.has(main.kind) && d) {
    const flags = d.flags ?? [];
    const has = (f: string) => flags.includes(f);
    // Problem prefix first, like Wireshark's "[TCP Retransmission]".
    if (main.kind === 'TcpRetransmission') label.push({ key: 'analysis.tcp.retransmission', args: {} });
    if (main.kind === 'TcpFastRetransmission') label.push({ key: 'analysis.tcp.fastRetransmission' });
    if (main.kind === 'TcpOutOfOrder') label.push({ key: 'analysis.tcp.outOfOrder' });
    if (main.kind === 'TcpDuplicateAck') label.push({ key: 'analysis.tcp.dupAck' });
    if (main.kind === 'TcpWindowUpdate') label.push({ key: 'analysis.tcp.windowUpdate' });
    if (kinds.includes('TcpZeroWindow')) label.push({ key: 'analysis.tcp.zeroWindow' });
    label.push({ text: flagText(flags) });
    if (d.relativeSeq !== null && d.relativeSeq !== undefined && (has('SYN') || has('FIN') || has('RST') || (d.payloadLength ?? 0) > 0 || !has('ACK')))
      label.push({ text: `seq=${d.relativeSeq}` });
    if (has('ACK') && d.relativeAck !== null && d.relativeAck !== undefined) label.push({ text: `ack=${d.relativeAck}` });
    if ((d.payloadLength ?? 0) > 0) label.push({ text: `len=${d.payloadLength}` });

    category =
      main.kind === 'TcpReset' ? 'reset'
      : main.kind === 'TcpRetransmission' || main.kind === 'TcpFastRetransmission' || main.kind === 'TcpOutOfOrder' || main.kind === 'TcpDuplicateAck' ? 'retransmission'
      : main.kind === 'TcpSyn' || main.kind === 'TcpSynAck' || kinds.includes('TcpHandshakeComplete') ? 'handshake'
      : main.kind === 'TcpFin' ? 'fin'
      : (d.payloadLength ?? 0) > 0 ? 'data'
      : 'ack';
  } else {
    category = main.kind.startsWith('Dns') ? 'dns' : main.kind.startsWith('Tls') || main.kind === 'QuicDetected' ? 'tls' : 'other';
    label.push({ key: `events.${main.kind}` });
  }

  // Application messages carried by this packet: TLS hello on a TCP segment, HTTP request ...
  for (const e of events) {
    if (e === main || !e.details?.message) continue;
    label.push({ key: `events.${e.kind}` });
    if (e.kind.startsWith('Tls')) category = category === 'retransmission' || category === 'reset' ? category : 'tls';
  }
  const detail = messageDetail(events);
  if (detail) label.push({ text: detail });

  const fromClient =
    typeof d?.fromClient === 'boolean' ? d.fromClient
    : FROM_CLIENT.has(main.kind) ? true
    : FROM_SERVER.has(main.kind) ? false
    : main.direction === 'inbound' ? false
    : main.direction === 'outbound' ? true
    : connection === null;
  return { packet, t: main.t, fromClient, category, label, kinds, events };
}

function flagText(flags: readonly string[]): string {
  const set = new Set(flags.filter((f) => f !== 'PSH' || flags.length === 1));
  if (set.has('SYN') && set.has('ACK')) return 'SYN-ACK';
  if (set.has('FIN') && set.has('ACK')) return 'FIN-ACK';
  if (set.has('RST') && set.has('ACK')) return 'RST-ACK';
  if (set.has('PSH')) set.delete('PSH');
  return [...set].join('-') || 'TCP';
}

/** Short protocol detail for message events, e.g. the DNS name, the SNI or "GET /index.html". */
function messageDetail(events: readonly NetEventDto[]): string | null {
  for (const e of events) {
    const m = e.details?.message as Record<string, unknown> | undefined;
    if (!m) continue;
    if (typeof m.serverName === 'string' && m.serverName) return m.serverName;
    if (typeof m.method === 'string') return `${m.method} ${String(m.target ?? '')}`.trim();
    if (typeof m.statusCode === 'number') return `${m.statusCode} ${String(m.reason ?? '')}`.trim();
    const questions = m.questions as Array<{ name?: string; type?: string | number }> | undefined;
    if (Array.isArray(questions) && questions[0]?.name) return questions[0].name;
    if (typeof m.version === 'string' && e.kind === 'QuicDetected') return m.version;
  }
  return null;
}

/**
 * C1 "summary / expand": runs of at least `minRun` plain data or ACK arrows in the same
 * direction are folded into one arrow ("12 data segments, 16 KB"). Problems, handshakes and
 * closes always stay visible. `expanded` holds the ids of runs the user opened.
 */
export function summarize(arrows: readonly Arrow[], minRun = 4, expanded: ReadonlySet<string> = new Set()): Arrow[] {
  const out: Arrow[] = [];
  let i = 0;
  while (i < arrows.length) {
    const a = arrows[i];
    if (a.category !== 'data' && a.category !== 'ack') {
      out.push(a);
      i++;
      continue;
    }
    let j = i;
    while (j < arrows.length && arrows[j].category === a.category && arrows[j].fromClient === a.fromClient) j++;
    const run = arrows.slice(i, j);
    const id = `${a.packet}-${run.length >= minRun ? run[run.length - 1].packet : a.packet}`;
    if (run.length >= minRun && !expanded.has(`${a.packet}`)) {
      const bytes = run.reduce((sum, r) => sum + (r.events[0]?.details?.payloadLength ?? 0), 0);
      out.push({
        ...a,
        label: [{ key: a.category === 'data' ? 'arrows.summaryData' : 'arrows.summaryAck', args: { count: run.length } }],
        summary: { count: run.length, bytes, packets: run.map((r) => r.packet), lastT: run[run.length - 1].t, id },
      });
    } else {
      out.push(...run);
    }
    i = j;
  }
  return out;
}
