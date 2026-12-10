// Capture filter preview: how many of the packets already in memory a capture filter (BPF) would
// have let through. Only the common subset is understood (host, net, port, portrange, tcp, udp,
// icmp, arp, ip, ip6, src/dst, less/greater, and/or/not and parentheses). Anything else returns
// null and the UI says that no preview is available; the real filter is still checked by the server.
import { rowTarget } from './filter';
import type { PacketRow } from './types';

type Test = (row: PacketRow) => boolean;

function tokenize(text: string): string[] | null {
  const tokens: string[] = [];
  const re = /\s*(&&|\|\||[()!]|[^\s()!&|]+)/y;
  let pos = 0;
  while (pos < text.length) {
    re.lastIndex = pos;
    const m = re.exec(text);
    if (!m) return text.slice(pos).trim() === '' ? tokens : null;
    tokens.push(m[1]);
    pos = re.lastIndex;
  }
  return tokens;
}

function ipv4ToInt(address: string): number | null {
  const parts = address.split('.');
  if (parts.length !== 4) return null;
  let value = 0;
  for (const p of parts) {
    if (!/^\d{1,3}$/.test(p) || Number(p) > 255) return null;
    value = value * 256 + Number(p);
  }
  return value;
}

const protocolsOf = (row: PacketRow) => rowTarget(row).protocols;
const isTcp = (row: PacketRow) => protocolsOf(row).has('tcp');
const isUdp = (row: PacketRow) => protocolsOf(row).has('udp');

class Parser {
  private i = 0;
  constructor(private readonly tokens: string[]) {}

  parse(): Test | null {
    const test = this.or();
    return test && this.i === this.tokens.length ? test : null;
  }

  private peek(): string | undefined { return this.tokens[this.i]?.toLowerCase(); }

  private or(): Test | null {
    let left = this.and();
    while (left && (this.peek() === 'or' || this.peek() === '||')) {
      this.i++;
      const right = this.and();
      if (!right) return null;
      const l = left;
      left = (r) => l(r) || right(r);
    }
    return left;
  }

  private and(): Test | null {
    let left = this.not();
    while (left && (this.peek() === 'and' || this.peek() === '&&')) {
      this.i++;
      const right = this.not();
      if (!right) return null;
      const l = left;
      left = (r) => l(r) && right(r);
    }
    return left;
  }

  private not(): Test | null {
    if (this.peek() === 'not' || this.peek() === '!') {
      this.i++;
      const inner = this.not();
      return inner ? (r) => !inner(r) : null;
    }
    return this.primary();
  }

  private primary(): Test | null {
    const word = this.peek();
    if (word === undefined) return null;
    if (word === '(') {
      this.i++;
      const inner = this.or();
      if (!inner || this.tokens[this.i] !== ')') return null;
      this.i++;
      return inner;
    }

    let dir: 'src' | 'dst' | 'any' = 'any';
    let proto: 'tcp' | 'udp' | null = null;
    let w = word;
    if (w === 'src' || w === 'dst') { dir = w; this.i++; w = this.peek() ?? ''; }
    if (w === 'tcp' || w === 'udp') {
      const next = this.tokens[this.i + 1]?.toLowerCase();
      if (next === 'port' || next === 'portrange') { proto = w; this.i++; w = this.peek() ?? ''; }
      else if (dir === 'any') { this.i++; return w === 'tcp' ? isTcp : isUdp; }
    }

    switch (w) {
      case 'ip': this.i++; return (r) => protocolsOf(r).has('ipv4');
      case 'ip6': this.i++; return (r) => protocolsOf(r).has('ipv6');
      case 'arp': this.i++; return (r) => r.proto === 'ARP';
      case 'icmp': this.i++; return (r) => r.proto === 'ICMP';
      case 'icmp6': this.i++; return (r) => r.proto === 'ICMPv6';
      case 'host': {
        const value = this.tokens[this.i + 1];
        if (!value || !/^[0-9a-f:.]+$/i.test(value)) return null; // names need a DNS lookup at capture time
        this.i += 2;
        return (r) => (dir !== 'dst' && r.src === value) || (dir !== 'src' && r.dst === value);
      }
      case 'net': {
        const value = this.tokens[this.i + 1];
        const m = value && /^(\d+\.\d+\.\d+\.\d+)\/(\d{1,2})$/.exec(value);
        const base = m ? ipv4ToInt(m[1]) : null;
        if (!m || base === null || Number(m[2]) > 32) return null;
        this.i += 2;
        const bits = Number(m[2]);
        const mask = bits === 0 ? 0 : (0xFFFFFFFF << (32 - bits)) >>> 0;
        const inNet = (a: string) => { const v = ipv4ToInt(a); return v !== null && ((v & mask) >>> 0) === ((base & mask) >>> 0); };
        return (r) => (dir !== 'dst' && inNet(r.src)) || (dir !== 'src' && inNet(r.dst));
      }
      case 'port':
      case 'portrange': {
        const value = this.tokens[this.i + 1];
        const range = value && /^(\d+)(?:-(\d+))?$/.exec(value);
        if (!range || (w === 'portrange' && range[2] === undefined)) return null;
        this.i += 2;
        const from = Number(range[1]), to = range[2] === undefined ? from : Number(range[2]);
        const inRange = (p: number | null | undefined) => typeof p === 'number' && p >= from && p <= to;
        return (r) => (proto === null || (proto === 'tcp' ? isTcp(r) : isUdp(r)))
          && ((dir !== 'dst' && inRange(r.srcPort)) || (dir !== 'src' && inRange(r.dstPort)));
      }
      case 'less':
      case 'greater': {
        const value = this.tokens[this.i + 1];
        if (!value || !/^\d+$/.test(value)) return null;
        this.i += 2;
        const n = Number(value);
        return w === 'less' ? (r) => r.len <= n : (r) => r.len >= n;
      }
      default: return null;
    }
  }
}

/** Compiles the supported subset of BPF; null when the expression uses something else. */
export function compileBpfPreview(expression: string): Test | null {
  const tokens = tokenize(expression.trim());
  if (!tokens || tokens.length === 0) return null;
  return new Parser(tokens).parse();
}

export interface BpfPreview { total: number; matched: number }

export function previewCaptureFilter(expression: string, rows: readonly PacketRow[]): BpfPreview | null {
  const test = compileBpfPreview(expression);
  if (!test) return null;
  let matched = 0;
  for (const row of rows) if (test(row)) matched++;
  return { total: rows.length, matched };
}
