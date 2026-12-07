// C1 — animated arrow (sequence) diagram, drawn like the figures in Kurose & Ross: the client
// and the server are vertical lines, every packet is a slanted arrow flowing between them.
// Only the rows in view are in the DOM, so connections with thousands of segments stay fast.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { buildArrows, summarize, type Arrow, type ArrowCategory, type LabelPart } from '../arrows';
import { displayName } from './connectionList';
import type { ConnectionInfo, NetEventDto } from '../types';

const CATEGORIES: ArrowCategory[] = ['handshake', 'data', 'ack', 'retransmission', 'reset', 'fin', 'dns', 'tls', 'other'];
const HEADER = 64;
const OVERSCAN = 12;

export interface ArrowDiagramHandlers {
  onSelect(arrow: Arrow): void;
}

export class ArrowDiagram {
  private connection: ConnectionInfo | null = null;
  private arrows: Arrow[] = [];
  private shown: Arrow[] = [];
  private expanded = new Set<string>();
  private playhead = Number.POSITIVE_INFINITY;
  private following = true;
  private zoomLevel = 1;
  private selected: number | null = null;
  private seen = new Set<number>();
  private queued = false;
  private sourceEvents: readonly NetEventDto[] = [];
  private readonly scroller: HTMLElement;
  private readonly legend: HTMLElement;
  private readonly heading: HTMLElement;

  constructor(host: HTMLElement, private readonly handlers: ArrowDiagramHandlers) {
    host.classList.add('arrow-diagram');
    host.innerHTML = `
      <div class="ad-toolbar">
        <div class="ad-heading"></div>
        <div class="ad-legend"></div>
        <div class="ad-zoom">
          <button type="button" class="ghost icon" data-zoom="-1">−</button>
          <button type="button" class="ghost icon" data-zoom="1">+</button>
        </div>
      </div>
      <div class="ad-scroll" tabindex="0"></div>`;
    this.scroller = host.querySelector('.ad-scroll')!;
    this.legend = host.querySelector('.ad-legend')!;
    this.heading = host.querySelector('.ad-heading')!;
    host.querySelectorAll<HTMLButtonElement>('[data-zoom]').forEach((b) => (b.onclick = () => this.zoom(Number(b.dataset.zoom))));
    this.scroller.addEventListener('scroll', () => this.queue());
    this.scroller.addEventListener('wheel', (e) => {
      if (!e.ctrlKey) return;
      e.preventDefault();
      this.zoom(e.deltaY < 0 ? 1 : -1);
    }, { passive: false });
    this.scroller.addEventListener('click', (e) => {
      const el = (e.target as Element).closest<SVGGElement>('[data-i]');
      if (!el) return;
      const arrow = this.shown[Number(el.dataset.i)];
      if (!arrow) return;
      if (arrow.summary) {
        this.expanded.add(String(arrow.packet));
        this.rebuild();
        return;
      }
      this.selected = arrow.packet;
      this.queue();
      this.handlers.onSelect(arrow);
    });
    new ResizeObserver(() => this.queue()).observe(this.scroller);
    this.renderLegend();
  }

  setConnection(connection: ConnectionInfo | null, events: readonly NetEventDto[]): void {
    const changed = connection?.key !== this.connection?.key;
    this.connection = connection;
    this.sourceEvents = events;
    if (changed) {
      this.expanded.clear();
      this.selected = null;
      this.seen.clear();
      this.scroller.scrollTop = 0;
    }
    this.rebuild(changed);
  }

  /** G2: only arrows up to the playhead are drawn; newly revealed ones animate in. */
  setPlayhead(t: number, following: boolean): void {
    this.playhead = following ? Number.POSITIVE_INFINITY : t;
    this.following = following;
    this.queue();
  }

  /** Moments the timeline can step through for this connection. */
  times(): number[] {
    return this.arrows.map((a) => a.t);
  }

  /** G5: the complete diagram up to the playhead as a detached SVG (not just the rows in view). */
  exportSvg(): SVGSVGElement | null {
    const holder = document.createElement('div');
    this.render(holder, true);
    return holder.querySelector('svg');
  }

  /** Where the animation starts and ends (first and last arrow time), for the GIF export. */
  timeRange(): [number, number] | null {
    return this.arrows.length ? [this.arrows[0].t, this.arrows[this.arrows.length - 1].t] : null;
  }

  zoom(direction: number): void {
    this.zoomLevel = Math.min(2.5, Math.max(0.5, this.zoomLevel * (direction > 0 ? 1.25 : 0.8)));
    this.queue();
  }

  selectPacket(n: number): void {
    this.selected = n;
    this.queue();
  }

  retranslate(): void {
    this.renderLegend();
    this.queue();
  }

  private rebuild(firstRender = false): void {
    this.arrows = buildArrows(this.sourceEvents, this.connection);
    this.shown = summarize(this.arrows, 4, this.expanded);
    // Arrows that already existed when a connection is opened do not animate.
    if (firstRender) for (const a of this.shown) if (a.t <= this.playhead) this.seen.add(a.packet);
    this.queue();
  }

  private queue(): void {
    if (this.queued) return;
    this.queued = true;
    requestAnimationFrame(() => {
      this.queued = false;
      this.render();
    });
  }

  private renderLegend(): void {
    this.legend.innerHTML = CATEGORIES.filter((c) => c !== 'other')
      .map((c) => `<span class="legend-item"><i class="swatch cat-${c}"></i>${escapeHtml(t(`arrows.category.${c}`))}</span>`)
      .join('');
  }

  private render(target: HTMLElement = this.scroller, full = false): void {
    const c = this.connection;
    if (!c) {
      this.heading.textContent = '';
      target.innerHTML = `<div class="empty">${escapeHtml(t('arrows.pickConnection'))}</div>`;
      return;
    }
    this.heading.innerHTML = `<strong>${escapeHtml(displayName(c))}</strong> <span class="muted">${escapeHtml(t('arrows.count', { count: this.arrows.length }))}${c.midStream ? ` · ${escapeHtml(t('arrows.midStream'))}` : ''}</span>`;

    const visible = this.shown.filter((a) => a.t <= this.playhead);
    if (visible.length === 0) {
      target.innerHTML = `<div class="empty">${escapeHtml(t(this.shown.length ? 'arrows.beforePlayhead' : 'arrows.noEvents'))}</div>`;
      return;
    }

    const width = Math.max(420, this.scroller.clientWidth - 8);
    const step = 34 * this.zoomLevel;
    const slope = step * 0.75;
    const left = Math.min(170, width * 0.22);
    const right = width - left;
    const height = HEADER + visible.length * step + slope + 24;
    const first = visible[0].t;

    if (this.following && !full) {
      // Live: keep the newest arrow in view.
      const bottom = height - this.scroller.clientHeight;
      if (bottom > 0 && this.scroller.scrollTop < bottom - step * 3) this.scroller.scrollTop = bottom;
    }
    const top = this.scroller.scrollTop;
    // The whole diagram is drawn when exporting (G5); otherwise only the rows in view.
    const start = full ? 0 : Math.max(0, Math.floor((top - HEADER) / step) - OVERSCAN);
    const end = full ? visible.length : Math.min(visible.length, Math.ceil((top + this.scroller.clientHeight - HEADER) / step) + OVERSCAN);

    let rows = '';
    for (let i = start; i < end; i++) {
      const a = visible[i];
      const index = this.shown.indexOf(a);
      const y0 = HEADER + i * step;
      const y1 = y0 + slope;
      const [x0, x1] = a.fromClient ? [left, right] : [right, left];
      const angle = (Math.atan2(y1 - y0, x1 - x0) * 180) / Math.PI;
      const midX = (x0 + x1) / 2;
      const midY = (y0 + y1) / 2;
      const label = escapeHtml(a.label.map(labelText).join(' '));
      const fresh = !full && !this.seen.has(a.packet);
      if (fresh) this.seen.add(a.packet);
      const cls = `arrow cat-${a.category}${a.summary ? ' summary' : ''}${a.packet === this.selected ? ' selected' : ''}${fresh ? ' enter' : ''}`;
      const flip = Math.abs(angle) > 90;
      rows += `<g class="${cls}" data-i="${index}">
        <text class="ad-time" x="${left - 10}" y="${y0 + 4}" text-anchor="end">+${((a.t - first) / 1000).toFixed(3)} s</text>
        <text class="ad-no" x="${right + 10}" y="${y0 + 4}">#${a.packet}</text>
        <line class="hit" x1="${x0}" y1="${y0}" x2="${x1}" y2="${y1}" />
        <line class="shaft" x1="${x0}" y1="${y0}" x2="${x1}" y2="${y1}" marker-end="url(#ah-${a.category})" pathLength="1" />
        <text class="ad-label" transform="translate(${midX} ${midY}) rotate(${flip ? angle - 180 : angle})" y="-6" text-anchor="middle">${a.summary ? '▸ ' : ''}${label}</text>
      </g>`;
    }

    const markers = CATEGORIES.map(
      (cat) => `<marker id="ah-${cat}" class="cat-${cat}" viewBox="0 0 10 10" refX="9" refY="5" markerUnits="userSpaceOnUse" markerWidth="11" markerHeight="11" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" /></marker>`,
    ).join('');
    const clientName = `${c.client.address}:${c.client.port}`;
    const serverName = displayName(c);
    target.innerHTML = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" style="font-size:${Math.round(12 * Math.min(1.3, Math.max(0.85, this.zoomLevel)))}px">
      <defs>${markers}</defs>
      <text class="ad-end" x="${left}" y="22" text-anchor="middle">${escapeHtml(t('arrows.client'))}</text>
      <text class="ad-end-sub" x="${left}" y="40" text-anchor="middle">${escapeHtml(clientName)}</text>
      <text class="ad-end" x="${right}" y="22" text-anchor="middle">${escapeHtml(t('arrows.server'))}</text>
      <text class="ad-end-sub" x="${right}" y="40" text-anchor="middle">${escapeHtml(serverName)}</text>
      <line class="lifeline" x1="${left}" y1="${HEADER - 12}" x2="${left}" y2="${height}" />
      <line class="lifeline" x1="${right}" y1="${HEADER - 12}" x2="${right}" y2="${height}" />
      ${rows}
    </svg>`;
  }
}

export function labelText(part: LabelPart): string {
  if ('text' in part) return part.text;
  const translated = t(part.key, part.args);
  if (part.key.startsWith('analysis.')) return `[${translated}]`;
  if (part.key.startsWith('events.') && translated === part.key) return part.key.slice(7);
  return translated;
}
