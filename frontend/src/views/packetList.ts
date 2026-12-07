// Virtualised packet list: only the visible rows exist in the DOM, so thousands of
// packets per second do not freeze the UI. Older rows beyond `limit` scroll out of the
// list (they stay in server memory and can be fetched again).
import { t } from '../i18n';
import { escapeHtml, flagBadge, hasProblem, notesPrefix, relativeTime, rowClass } from '../format';
import type { PacketRow } from '../types';
export type { PacketRow };

const ROW_HEIGHT = 24;
const OVERSCAN = 10;

export class PacketList {
  private rows: PacketRow[] = [];
  /** Rows passing the display filter (G1); same array as `rows` when no filter is set. */
  private view: PacketRow[] = [];
  private filter: ((row: PacketRow) => boolean) | null = null;
  /** G2: rows after the playhead are dimmed while replaying. */
  private playhead: number | null = null;
  private firstTime: number | null = null;
  private autoScroll = true;
  private renderQueued = false;
  private selected: number | null = null;
  private readonly viewport: HTMLDivElement;
  private readonly spacer: HTMLDivElement;
  private readonly body: HTMLDivElement;
  private readonly header: HTMLDivElement;
  private readonly footer: HTMLDivElement;
  private readonly empty: HTMLDivElement;

  constructor(
    host: HTMLElement,
    private limit: number,
    private readonly onSelect: (n: number) => void,
  ) {
    host.classList.add('packet-list');
    host.innerHTML = `
      <div class="pl-header"></div>
      <div class="pl-viewport" tabindex="0">
        <div class="pl-spacer"></div>
        <div class="pl-body"></div>
        <div class="pl-empty"></div>
      </div>
      <div class="pl-footer"></div>`;
    this.header = host.querySelector('.pl-header')!;
    this.viewport = host.querySelector('.pl-viewport')!;
    this.spacer = host.querySelector('.pl-spacer')!;
    this.body = host.querySelector('.pl-body')!;
    this.footer = host.querySelector('.pl-footer')!;
    this.empty = host.querySelector('.pl-empty')!;

    this.viewport.addEventListener('scroll', () => {
      const atBottom = this.viewport.scrollTop + this.viewport.clientHeight >= this.viewport.scrollHeight - ROW_HEIGHT * 2;
      this.autoScroll = atBottom;
      this.queueRender();
    });
    this.body.addEventListener('click', (e) => {
      const row = (e.target as HTMLElement).closest<HTMLElement>('[data-n]');
      if (row) this.select(Number(row.dataset.n));
    });
    this.viewport.addEventListener('keydown', (e) => this.onKey(e));
    new ResizeObserver(() => this.queueRender()).observe(this.viewport);
    this.renderHeader();
  }

  setLimit(limit: number): void {
    this.limit = limit;
    this.trim();
    this.queueRender();
  }

  /** Called when the server starts a new session: packet numbers restart at 1. */
  clear(): void {
    this.rows = [];
    this.view = this.filter ? [] : this.rows;
    this.firstTime = null;
    this.selected = null;
    this.autoScroll = true;
    this.queueRender();
  }

  /** The total count reported by the server (may exceed what is kept in the list). */
  total = 0;

  append(batch: PacketRow[]): void {
    // Rows may arrive twice (initial fetch + live stream): keep numbers strictly increasing.
    const lastN = this.rows.length > 0 ? this.rows[this.rows.length - 1].n : 0;
    const fresh = batch.filter((r) => r.n > lastN);
    if (fresh.length === 0) return;
    if (this.firstTime === null) this.firstTime = fresh[0].t;
    for (const row of fresh) {
      this.rows.push(row);
      if (this.filter && this.filter(row)) this.view.push(row);
    }
    if (!this.filter) this.view = this.rows;
    this.trim();
    this.queueRender();
  }

  /** G1: shows only rows that match; null shows everything. */
  setFilter(filter: ((row: PacketRow) => boolean) | null): void {
    this.filter = filter;
    this.view = filter ? this.rows.filter(filter) : this.rows;
    this.queueRender();
  }

  /** Number of rows passing the filter. */
  get visibleCount(): number {
    return this.view.length;
  }

  setPlayhead(t: number | null): void {
    if (t === this.playhead) return;
    this.playhead = t;
    this.queueRender();
  }

  /** Selects and scrolls to packet `n` without notifying (used by the arrow diagram and timeline). */
  reveal(n: number): void {
    this.selected = n;
    const index = this.view.findIndex((r) => r.n === n);
    if (index >= 0) {
      this.autoScroll = false;
      const top = index * ROW_HEIGHT;
      if (top < this.viewport.scrollTop || top > this.viewport.scrollTop + this.viewport.clientHeight - ROW_HEIGHT)
        this.viewport.scrollTop = Math.max(0, top - this.viewport.clientHeight / 2);
    }
    this.queueRender();
  }

  /** The row at or just before capture time `t` (for the timeline). */
  rowAt(t: number): PacketRow | null {
    let found: PacketRow | null = null;
    for (const r of this.view) {
      if (r.t > t) break;
      found = r;
    }
    return found;
  }

  /** Rows passing the display filter (all rows when there is none). */
  visibleRows(): readonly PacketRow[] {
    return this.view;
  }

  row(n: number): PacketRow | undefined {
    return this.rows.find((r) => r.n === n);
  }

  retranslate(): void {
    this.renderHeader();
    this.queueRender();
  }

  private trim(): void {
    const excess = this.rows.length - this.limit;
    if (excess > 0) {
      const removed = this.rows.splice(0, excess);
      if (this.filter) {
        const last = removed[removed.length - 1].n;
        let drop = 0;
        while (drop < this.view.length && this.view[drop].n <= last) drop++;
        if (drop) this.view.splice(0, drop);
      } else this.view = this.rows;
    }
  }

  private select(n: number): void {
    this.selected = n;
    this.autoScroll = false;
    this.queueRender();
    this.onSelect(n);
  }

  private onKey(e: KeyboardEvent): void {
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    const index = this.view.findIndex((r) => r.n === this.selected);
    const next = Math.min(this.view.length - 1, Math.max(0, index + (e.key === 'ArrowDown' ? 1 : -1)));
    if (this.view[next]) {
      this.select(this.view[next].n);
      const top = next * ROW_HEIGHT;
      if (top < this.viewport.scrollTop) this.viewport.scrollTop = top;
      else if (top + ROW_HEIGHT > this.viewport.scrollTop + this.viewport.clientHeight)
        this.viewport.scrollTop = top + ROW_HEIGHT - this.viewport.clientHeight;
    }
  }

  private queueRender(): void {
    if (this.renderQueued) return;
    this.renderQueued = true;
    requestAnimationFrame(() => {
      this.renderQueued = false;
      this.render();
    });
  }

  private renderHeader(): void {
    const cols = ['no', 'time', 'source', 'destination', 'protocol', 'length', 'info'];
    this.header.innerHTML = cols.map((c) => `<div class="pl-cell pl-${c}">${escapeHtml(t(`packets.${c}`))}</div>`).join('');
  }

  private marked = new Set<number>();

  /** Bookmarked packets (G4) get a star and a highlight. */
  setMarked(numbers: Set<number>): void {
    this.marked = numbers;
    this.queueRender();
  }

  private render(): void {
    this.spacer.style.height = `${this.view.length * ROW_HEIGHT}px`;
    this.empty.textContent = this.rows.length === 0 ? t('packets.empty') : this.view.length === 0 ? t('filter.noMatch') : '';
    this.empty.hidden = this.view.length > 0;

    if (this.autoScroll) this.viewport.scrollTop = this.viewport.scrollHeight;

    const start = Math.max(0, Math.floor(this.viewport.scrollTop / ROW_HEIGHT) - OVERSCAN);
    const visible = Math.ceil(this.viewport.clientHeight / ROW_HEIGHT) + OVERSCAN * 2;
    const end = Math.min(this.view.length, start + visible);
    const first = this.firstTime ?? 0;

    let html = '';
    for (let i = start; i < end; i++) {
      const r = this.view[i];
      const badge = flagBadge(r.flags);
      const cls = rowClass(r.proto, r.flags) + (hasProblem(r.notes) ? ' row-problem' : '') + (r.n === this.selected ? ' selected' : '') + (this.playhead !== null && r.t > this.playhead ? ' future' : '') + (this.marked.has(r.n) ? ' bookmarked' : '');
      const info = notesPrefix(r.notes, (k) => t(k)) + r.info;
      const dst = r.domain && r.domain !== r.dst ? `${r.dst} (${r.domain})` : r.dst;
      html += `<div class="pl-row ${cls}" data-n="${r.n}" style="top:${i * ROW_HEIGHT}px">
        <div class="pl-cell pl-no">${this.marked.has(r.n) ? '<span class="star">★</span>' : ''}${r.n}</div>
        <div class="pl-cell pl-time">${relativeTime(r.t, first)}</div>
        <div class="pl-cell pl-source" title="${escapeHtml(r.src)}">${escapeHtml(r.src)}</div>
        <div class="pl-cell pl-destination" title="${escapeHtml(dst)}">${escapeHtml(dst)}</div>
        <div class="pl-cell pl-protocol">${escapeHtml(r.proto)}</div>
        <div class="pl-cell pl-length">${r.len}</div>
        <div class="pl-cell pl-info">${badge ? `<span class="flag-badge">${escapeHtml(badge)}</span>` : ''}${escapeHtml(info)}</div>
      </div>`;
    }
    this.body.innerHTML = html;

    const parts: string[] = [];
    if (this.filter) parts.push(t('filter.matching', { shown: this.view.length, total: this.rows.length }));
    if (this.total > this.rows.length) parts.push(t('packets.showing', { shown: this.rows.length, total: this.total }));
    this.footer.textContent = parts.join(' · ');
  }
}
