// Glossary terms that can be found in a capture: term id -> display filter that shows the matching packets.
// Terms without an entry are concepts (for example "subnet") that are not a field of one packet.
import { parseFilter, rowTarget } from './filter';
import type { PacketRow } from './types';

export const TERM_FILTERS: Readonly<Record<string, string>> = {
  syn: 'tcp.flags.syn == 1',
  ack: 'tcp.flags.ack == 1',
  fin: 'tcp.flags.fin == 1',
  rst: 'tcp.flags.rst == 1',
  handshake: 'tcp.flags.syn == 1',
  retransmission: 'event:retransmission or event:fastretransmission',
  dupack: 'event:dupack',
  window: 'event:zerowindow or event:windowupdate',
  sni: 'tls.handshake.extensions_server_name contains "."',
  tls: 'proto:tls',
  quic: 'proto:quic',
  dns: 'proto:dns',
  arp: 'proto:arp',
  dhcp: 'proto:dhcp',
  icmp: 'proto:icmp',
  mqtt: 'proto:mqtt',
  ntp: 'proto:ntp',
  snmp: 'proto:snmp',
  syslog: 'proto:syslog',
  sip: 'proto:sip',
  rtp: 'proto:rtp',
  bgp: 'proto:bgp',
  ospf: 'proto:ospf',
  radius: 'proto:radius',
  kerberos: 'proto:kerberos',
  ldap: 'proto:ldap',
  vxlan: 'proto:vxlan',
  lldp: 'proto:lldp',
  stp: 'proto:stp',
  vlan: 'proto:vlan',
  websocket: 'proto:websocket',
  http2: 'proto:http2',
  grpc: 'proto:grpc',
};

/** Filter for a glossary term, or null when the term is not something a packet carries. */
export function filterForTerm(id: string): string | null {
  return TERM_FILTERS[id] ?? null;
}

/** How many of `rows` the term's filter matches (0 when the term has no filter). */
export function countMatches(id: string, rows: readonly PacketRow[], context?: (row: PacketRow) => { app: string | null; bookmarked: boolean }): number {
  const text = filterForTerm(id);
  if (!text) return 0;
  const parsed = parseFilter(text);
  if (!parsed.ok) return 0;
  let n = 0;
  for (const row of rows) if (parsed.test(rowTarget(row, context?.(row) ?? {}))) n++;
  return n;
}
