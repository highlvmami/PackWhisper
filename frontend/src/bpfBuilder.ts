// Item 20: builds a capture filter (BPF) from plain choices, so nobody has to remember the syntax.

export interface BpfParts {
  protocol: '' | 'tcp' | 'udp' | 'icmp' | 'icmp6' | 'arp' | 'ip' | 'ip6';
  direction: '' | 'src' | 'dst';
  host: string;
  net: string;
  port: string;
  not: boolean;
}

export interface BpfResult { expression: string; error: string | null }

const HOST = /^(?:\d{1,3}(?:\.\d{1,3}){3}|[0-9a-fA-F:]+:[0-9a-fA-F:.]*|[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?)$/;
const NET = /^(?:\d{1,3}(?:\.\d{1,3}){3}\/\d{1,2}|[0-9a-fA-F:]+\/\d{1,3})$/;
const PORT = /^\d{1,5}(?:-\d{1,5})?$/;

export function buildBpf(p: BpfParts): BpfResult {
  const parts: string[] = [];
  const dir = p.direction ? `${p.direction} ` : '';
  if (p.protocol) parts.push(p.protocol);
  const host = p.host.trim();
  if (host) {
    if (!HOST.test(host)) return { expression: '', error: 'host' };
    parts.push(`${dir}host ${host}`);
  }
  const net = p.net.trim();
  if (net) {
    if (!NET.test(net)) return { expression: '', error: 'net' };
    parts.push(`${dir}net ${net}`);
  }
  const port = p.port.trim();
  if (port) {
    if (!PORT.test(port) || port.split('-').some((x) => Number(x) < 1 || Number(x) > 65535)) return { expression: '', error: 'port' };
    parts.push(`${dir}${port.includes('-') ? 'portrange' : 'port'} ${port}`);
  }
  if (parts.length === 0) return { expression: '', error: null };
  const joined = parts.join(' and ');
  return { expression: p.not ? `not (${joined})` : joined, error: null };
}
