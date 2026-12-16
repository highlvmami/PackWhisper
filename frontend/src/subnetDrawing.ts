// Visual subnet drawing: the address as a row of bits (network bits and host bits, with the boundary
// marked) and the parts of a split as blocks of the parent network, to scale. Pure functions that
// return SVG text, so they can be tested without a browser.
import type { SubnetInfo, SubnetPart } from './toolsTypes';

const CELL = 18;
const ROW_GAP = 26;
const GROUP_GAP = 6;

/** Only the 0 and 1 characters of "11000000.10101000..." or "2001:0db8:...". */
export function bitsOf(text: string): string {
  return text.replace(/[^01]/g, '');
}

const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]!);

/**
 * The address in rows of 32 bits (one row for IPv4, four for IPv6), in groups of 8. Network bits get one
 * style, host bits another, and a vertical line marks the prefix boundary, so the picture does not depend on colour.
 */
export function bitsDrawing(addressBits: string, prefix: number, labels: { network: string; host: string }): string {
  const bits = bitsOf(addressBits);
  const rows = Math.max(1, Math.ceil(bits.length / 32));
  const width = 32 * CELL + 3 * GROUP_GAP + 2;
  const height = rows * ROW_GAP + 28;
  const x = (i: number) => (i % 32) * CELL + Math.floor((i % 32) / 8) * GROUP_GAP + 1;
  const y = (i: number) => Math.floor(i / 32) * ROW_GAP + 2;
  let cells = '';
  for (let i = 0; i < bits.length; i++) {
    const net = i < prefix;
    cells += `<g><rect class="sd-bit ${net ? 'sd-net' : 'sd-host'}" x="${x(i)}" y="${y(i)}" width="${CELL - 2}" height="20" rx="3"/>` +
      `<text class="sd-text" x="${x(i) + (CELL - 2) / 2}" y="${y(i) + 14}" text-anchor="middle">${bits[i]}</text></g>`;
  }
  let boundary = '';
  if (prefix > 0 && prefix < bits.length) {
    const row = Math.floor(prefix / 32);
    // A prefix that ends exactly at the end of a row has no boundary inside that row.
    if (prefix % 32 !== 0) {
      const bx = x(prefix) - 2;
      boundary = `<line class="sd-boundary" x1="${bx}" y1="${row * ROW_GAP - 2}" x2="${bx}" y2="${row * ROW_GAP + 24}"/>`;
    }
  }
  const legendY = rows * ROW_GAP + 14;
  const legend = `<rect class="sd-bit sd-net" x="1" y="${legendY - 10}" width="12" height="12" rx="2"/><text class="sd-label" x="18" y="${legendY}">${esc(labels.network)} (${prefix})</text>` +
    `<rect class="sd-bit sd-host" x="${width / 2}" y="${legendY - 10}" width="12" height="12" rx="2"/><text class="sd-label" x="${width / 2 + 17}" y="${legendY}">${esc(labels.host)} (${bits.length - prefix})</text>`;
  return `<svg class="subnet-bits" viewBox="0 0 ${width} ${height}" role="img" aria-label="${esc(`${labels.network}: ${prefix}, ${labels.host}: ${bits.length - prefix}`)}">${cells}${boundary}${legend}</svg>`;
}

export interface Block { name: string; label: string; share: number; free: boolean }

/** Parts as shares of the parent network (2^(parentPrefix - partPrefix)), plus what is left over. */
export function partBlocks(parentPrefix: number, parts: readonly SubnetPart[], freeName: string): Block[] {
  const blocks: Block[] = parts.map((p) => ({ name: p.name, label: `${p.subnet.network}/${p.subnet.prefix}`, share: Math.pow(2, parentPrefix - p.subnet.prefix), free: false }));
  const used = blocks.reduce((s, b) => s + b.share, 0);
  const rest = 1 - used;
  if (rest > 1e-9) blocks.push({ name: freeName, label: `${Math.round(rest * 1000) / 10} %`, share: rest, free: true });
  return blocks;
}

/** One bar for the parent network, cut into the parts (widths to scale, with a minimum so tiny parts stay visible). */
export function partsDrawing(parent: SubnetInfo, parts: readonly SubnetPart[], freeName: string): string {
  const blocks = partBlocks(parent.prefix, parts, freeName);
  const total = 760;
  const min = 6;
  const raw = blocks.map((b) => Math.max(min, b.share * total));
  const scale = total / raw.reduce((s, w) => s + w, 0);
  let x = 0;
  let out = '';
  blocks.forEach((b, i) => {
    const w = raw[i] * scale;
    const text = w > 90 ? `<text class="sd-text" x="${x + w / 2}" y="22" text-anchor="middle">${esc(b.name)}</text><text class="sd-label" x="${x + w / 2}" y="40" text-anchor="middle">${esc(b.label)}</text>` : '';
    out += `<g><title>${esc(`${b.name}: ${b.label}`)}</title><rect class="sd-part ${b.free ? 'sd-free' : `sd-p${i % 6}`}" x="${x + 0.5}" y="2" width="${Math.max(1, w - 1)}" height="50" rx="4"/>${text}</g>`;
    x += w;
  });
  return `<svg class="subnet-parts" viewBox="0 0 ${total} 56" role="img" aria-label="${esc(`${parent.network}/${parent.prefix}: ${blocks.map((b) => `${b.name} ${b.label}`).join(', ')}`)}">${out}</svg>`;
}
