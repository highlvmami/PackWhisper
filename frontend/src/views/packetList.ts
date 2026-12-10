// Virtualised packet list: only the visible rows exist in the DOM, so thousands of
// packets per second do not freeze the UI. Older rows beyond `limit` scroll out of the
// list (they stay in server memory and can be fetched again).
import { t } from '../i18n';
import { escapeHtml, flagBadge, hasProblem, notesPrefix, rowClass } from '../format';
import type { PacketRow } from '../types';
import { cellText, DEFAULT_COLUMNS, gridTemplate, isField, type ColumnSetting } from '../columns';
export type { PacketRow };

/** What the list needs from the outside to fill app and field columns, tint rows and open menus. */
export interface PacketListHooks {
  app?: (row: PacketRow) => string | null;
  /** Fetches protocol field values for packets (P10). */
  loadFields?: (numbers: number[], keys: string[]) => Promise<Record<string, Record<string, string>>>;
  /** Colour of a row (P9), or null. */
  colorOf?: (row: PacketRow) => string | null;
  onContextMenu?: (row: PacketRow, x: number, y: number) => void;
  onColumnsChange?: (columns: ColumnSetting[]) => void;
  /** Right-click or the menu button on a header. */
  onHeaderMenu?: (x: number, y: number) => void;
}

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
  private columns: ColumnSetting[] = [...DEFAULT_COLUMNS];
  private hooks: PacketListHooks = {};
  private readonly fieldCache = new Map<string, string>();
  private readonly fieldPending = new Set<string>();
  private fieldTimer: number | undefined;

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
    this.body.addEventListener('contextmenu', (e) => {
      const row = (e.target as HTMLElement).closest<HTMLElement>('[data-n]');
      if (!row || !this.hooks.onContextMenu) return;
      e.preventDefault();
      const n = Number(row.dataset.n);
      this.select(n);
      const packet = this.row(n);
      if (packet) this.hooks.onContextMenu(packet, e.clientX, e.clientY);
    });
    this.header.addEventListener('contextmenu', (e) => {
      if (!this.hooks.onHeaderMenu) return;
      e.preventDefault();
      this.hooks.onHeaderMenu(e.clientX, e.clientY);
    });
    this.viewport.addEventListener('keydown', (e) => this.onKey(e));
    new ResizeObserver(() => this.queueRender()).observe(this.viewport);
    this.renderHeader();
  }

  setHooks(hooks: PacketListHooks): void {
    this.hooks = hooks;
  }

  /** P10: sets which columns are shown (and their order and widths). */
  setColumns(columns: readonly ColumnSetting[] | null): void {
    this.columns = columns && columns.length > 0 ? columns.map((c) => ({ ...c })) : [...DEFAULT_COLUMNS];
    this.renderHeader();
    this.queueRender();
  }

  /** Forces tint/colour recomputation (rules changed). */
  refresh(): void {
    this.queueRender();
  }

  /** The selected packet number, if any. */
  get selectedNumber(): number | null {
    return this.selected;
  }

  setLimit(limit: number): void {
    this.limit = limit;
    this.trim();
    this.queueRender();
  }

  /** Called when the server starts a new session: packet numbers restart at 1. */
  clear(): void {
    this.rows = [];
    this.fieldCache.clear();
    this.view = this.filter ? [] : this.rows;
    this.firstTime = null;
    this.flagged.clear();
    this.timeRef = null;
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

  /** Every row the list holds, whatever the display filter says. */
  allRows(): readonly PacketRow[] {
    return this.rows;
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
    this.header.style.gridTemplateColumns = gridTemplate(this.columns);
    this.header.innerHTML = this.columns.map((c, i) => {
      const title = c.title || (isField(c) ? c.field! : t(`packets.${c.id}`));
      return `<div class="pl-cell pl-head" data-col="${i}" title="${escapeHtml(title)}">${escapeHtml(title)}<span class="col-grip" data-grip="${i}" role="separator" aria-orientation="vertical" aria-label="${escapeHtml(t('columns.resize'))}"></span></div>`;
    }).join('');
    this.header.querySelectorAll<HTMLElement>('[data-grip]').forEach((grip) => {
      grip.addEventListener('pointerdown', (e) => this.startResize(e, Number(grip.dataset.grip)));
    });
  }

  private startResize(e: PointerEvent, index: number): void {
    e.preventDefault();
    e.stopPropagation();
    const grip = e.currentTarget as HTMLElement;
    grip.setPointerCapture(e.pointerId);
    const cell = grip.parentElement as HTMLElement;
    const startX = e.clientX;
    const startWidth = cell.getBoundingClientRect().width;
    const move = (m: PointerEvent) => {
      this.columns[index] = { ...this.columns[index], width: Math.round(Math.max(40, Math.min(900, startWidth + m.clientX - startX))) };
      this.header.style.gridTemplateColumns = gridTemplate(this.columns);
      this.queueRender();
    };
    const up = () => {
      grip.removeEventListener('pointermove', move);
      grip.removeEventListener('pointerup', up);
      this.hooks.onColumnsChange?.(this.columns.map((c) => ({ ...c })));
    };
    grip.addEventListener('pointermove', move);
    grip.addEventListener('pointerup', up);
  }

  /** Asks the server for field values of the visible rows that the cache lacks (P10). */
  private requestFields(rows: PacketRow[]): void {
    const keys = this.columns.filter(isField).map((c) => c.field!);
    if (keys.length === 0 || !this.hooks.loadFields) return;
    for (const r of rows) {
      for (const k of keys) {
        const id = `${r.n}|${k}`;
        if (!this.fieldCache.has(id)) this.fieldPending.add(String(r.n));
      }
    }
    if (this.fieldPending.size === 0) return;
    clearTimeout(this.fieldTimer);
    this.fieldTimer = window.setTimeout(async () => {
      const numbers = [...this.fieldPending].slice(0, 200).map(Number);
      numbers.forEach((n) => this.fieldPending.delete(String(n)));
      try {
        const result = await this.hooks.loadFields!(numbers, keys);
        for (const n of numbers) {
          const values = result[String(n)] ?? {};
          // An empty string marks "this packet has no such field" so we don't ask again.
          for (const k of keys) this.fieldCache.set(`${n}|${k}`, values[k] ?? '');
        }
      } catch { for (const n of numbers) for (const k of keys) this.fieldCache.set(`${n}|${k}`, ''); }
      this.queueRender();
    }, 80);
  }

  private marked = new Set<number>();
  /** Packets the user flagged with M (kept for this session only, unlike bookmarks). */
  private flagged = new Set<number>();
  private timeRef: { n: number; t: number } | null = null;

  /** Toggles the flag of packet `n`; returns whether it is flagged now. */
  toggleFlag(n: number): boolean {
    const on = !this.flagged.delete(n);
    if (on) this.flagged.add(n);
    this.queueRender();
    return on;
  }

  isFlagged(n: number): boolean { return this.flagged.has(n); }

  flaggedCount(): number { return this.flagged.size; }

  /** Next (dir 1) or previous (dir -1) flagged packet in the visible rows, wrapping around. */
  nextFlagged(from: number | null, dir: 1 | -1): number | null {
    const rows = this.view.filter((r) => this.flagged.has(r.n));
    if (rows.length === 0) return null;
    if (from === null) return (dir === 1 ? rows[0] : rows[rows.length - 1]).n;
    const found = dir === 1 ? rows.find((r) => r.n > from) : [...rows].reverse().find((r) => r.n < from);
    return (found ?? (dir === 1 ? rows[0] : rows[rows.length - 1])).n;
  }

  /** Makes packet `n` the time reference; null or the same packet again clears it. */
  setTimeRef(n: number | null): boolean {
    const row = n === null ? undefined : this.rows.find((r) => r.n === n);
    this.timeRef = row && this.timeRef?.n !== row.n ? { n: row.n, t: row.t } : null;
    this.queueRender();
    return this.timeRef !== null;
  }

  hasTimeRef(): boolean { return this.timeRef !== null; }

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
    const grid = gridTemplate(this.columns);
    this.requestFields(this.view.slice(start, end));
    for (let i = start; i < end; i++) {
      const r = this.view[i];
      const badge = flagBadge(r.flags);
      const cls = rowClass(r.proto, r.flags) + (hasProblem(r.notes) ? ' row-problem' : '') + (r.n === this.selected ? ' selected' : '') + (this.playhead !== null && r.t > this.playhead ? ' future' : '') + (this.marked.has(r.n) ? ' bookmarked' : '') + (this.flagged.has(r.n) ? ' flagged' : '') + (this.timeRef?.n === r.n ? ' time-ref' : '');
      const tint = this.hooks.colorOf?.(r) ?? null;
      const ctx = {
        firstTime: first,
        timeRef: this.timeRef?.t ?? null,
        app: (row: PacketRow) => this.hooks.app?.(row) ?? null,
        field: (row: PacketRow, key: string) => this.fieldCache.get(`${row.n}|${key}`),
      };
      const cells = this.columns.map((c) => {
        let text = cellText(c, r, ctx);
        if (c.id === 'info') text = notesPrefix(r.notes, (k) => t(k)) + text;
        if (c.id === 'destination' && r.domain && r.domain !== r.dst) text = `${r.dst} (${r.domain})`;
        if (c.id === 'time' && this.timeRef?.n === r.n) text = `* REF * ${text}`;
        const lead = c.id === 'no' && this.marked.has(r.n) ? '<span class="star">★</span>' : c.id === 'info' && badge ? `<span class="flag-badge">${escapeHtml(badge)}</span>` : '';
        const numeric = c.id === 'no' || c.id === 'length' ? ' pl-num' : '';
        return `<div class="pl-cell pl-${isField(c) ? 'field' : c.id}${numeric}" title="${escapeHtml(text)}">${lead}${escapeHtml(text)}</div>`;
      }).join('');
      const style = `top:${i * ROW_HEIGHT}px${tint ? `;--tint:${tint}` : ''}`;
      html += `<div class="pl-row ${cls}${tint ? ' tinted' : ''}" data-n="${r.n}" style="${style};grid-template-columns:${grid}" role="row" aria-selected="${r.n === this.selected}">${cells}</div>`;
    }
    this.body.innerHTML = html;

    const parts: string[] = [];
    if (this.filter) parts.push(t('filter.matching', { shown: this.view.length, total: this.rows.length }));
    if (this.total > this.rows.length) parts.push(t('packets.showing', { shown: this.rows.length, total: this.total }));
    this.footer.textContent = parts.join(' · ');
  }
}
