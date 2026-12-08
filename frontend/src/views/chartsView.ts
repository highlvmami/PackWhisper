// "Grafikler" tab: C3 time–sequence graph, C4 throughput, C7 protocol distribution, C8 sliding window.
// Everything is drawn as SVG with D3 scales/axes/shapes so it can be exported (G5).
import { axisBottom, axisLeft } from 'd3-axis';
import { max } from 'd3-array';
import { scaleLinear, type ScaleLinear } from 'd3-scale';
import { select } from 'd3-selection';
import { arc, area, curveStepAfter, line, pie, stack } from 'd3-shape';
import { t } from '../i18n';
import { escapeHtml, formatBytes, formatNumber } from '../format';
import {
  bitsPerSecond, buildTrace, formatRate, sackBlocks, windowAt, windowCells,
  type SackBlock, type TcpTrace, type ThroughputData,
} from '../chartData';
import { formatSeconds, NS, seriesColor, sizeOf, styleAxis, theme } from './chartKit';
import type { ConnectionInfo, NetEventDto } from '../types';

export type ChartKind = 'seqack' | 'throughput' | 'protocols' | 'window';
export const CHART_KINDS: readonly ChartKind[] = ['seqack', 'throughput', 'protocols', 'window'];

export interface ProtocolShare {
  protocol: string;
  packets: number;
  bytes: number;
}

export interface ChartsDeps {
  connection(): ConnectionInfo | null;
  events(key: string): readonly NetEventDto[];
  throughput(connection: string | null): Promise<ThroughputData>;
  protocols(): Promise<ProtocolShare[]>;
  fields(numbers: number[], keys: string[]): Promise<Record<string, Record<string, string>>>;
  /** Capture time of the playhead; null while following live data. */
  playhead(): number | null;
}

type Scope = 'all' | 'connection' | 'apps';
const M = { top: 34, right: 22, bottom: 38, left: 70 };

export class ChartsView {
  private kind: ChartKind = 'seqack';
  private scope: Scope = 'all';
  private protocolBy: 'packets' | 'bytes' = 'bytes';
  private windowTime: number | null = null;
  private readonly bar: HTMLElement;
  private readonly body: HTMLElement;
  private readonly info: HTMLElement;
  private sack = new Map<string, SackBlock[]>();
  private sackRequested = new Set<string>();
  private token = 0;
  private visible = false;

  constructor(host: HTMLElement, private readonly deps: ChartsDeps) {
    host.classList.add('charts-view');
    host.innerHTML = `<div class="cv-bar"></div><div class="cv-body"></div><div class="cv-info"></div>`;
    this.bar = host.querySelector('.cv-bar')!;
    this.body = host.querySelector('.cv-body')!;
    this.info = host.querySelector('.cv-info')!;
    this.bar.addEventListener('click', (e) => {
      const button = (e.target as HTMLElement).closest<HTMLElement>('[data-kind], [data-scope], [data-by]');
      if (!button) return;
      if (button.dataset.kind) this.kind = button.dataset.kind as ChartKind;
      if (button.dataset.scope) this.scope = button.dataset.scope as Scope;
      if (button.dataset.by) this.protocolBy = button.dataset.by as 'packets' | 'bytes';
      this.render();
    });
    this.bar.addEventListener('input', (e) => {
      const slider = (e.target as HTMLElement).closest<HTMLInputElement>('[data-time]');
      if (slider) { this.windowTime = Number(slider.value); void this.draw(); }
    });
    new ResizeObserver(() => { if (this.visible) void this.draw(); }).observe(this.body);
  }

  /** Opens the throughput chart stacked by application (N5). */
  showApps(): void {
    this.kind = 'throughput';
    this.scope = 'apps';
    this.render();
  }

  /** Called by the tab switcher: charts only redraw while visible. */
  setVisible(visible: boolean): void {
    this.visible = visible;
    if (visible) this.render();
  }

  /** Data changed (new events, other connection, theme): redraw if shown. */
  refresh(): void {
    if (this.visible) void this.draw();
  }

  /** The SVG currently shown (for the G5 export), null when the view shows a message. */
  svg(): SVGSVGElement | null {
    return this.body.querySelector<SVGSVGElement>('svg.chart');
  }

  exportName(): string {
    const c = this.deps.connection();
    return `${this.kind}${c ? `-${c.domain ?? c.server.address}` : ''}`;
  }

  /** The bar with the chart choice and the options of the chosen chart. */
  private render(): void {
    const tabs = CHART_KINDS.map((k) => `<button type="button" class="cv-tab ${k === this.kind ? 'active' : ''}" data-kind="${k}" aria-pressed="${k === this.kind}">${escapeHtml(t(`charts.${k}`))}</button>`).join('');
    let options = '';
    if (this.kind === 'throughput') {
      options = (['all', 'connection', 'apps'] as const).map((s) => `<button type="button" class="cv-opt ${s === this.scope ? 'active' : ''}" data-scope="${s}">${escapeHtml(t(`charts.scope${s[0].toUpperCase()}${s.slice(1)}`))}</button>`).join('');
    } else if (this.kind === 'protocols') {
      options = (['bytes', 'packets'] as const).map((s) => `<button type="button" class="cv-opt ${s === this.protocolBy ? 'active' : ''}" data-by="${s}">${escapeHtml(t(s === 'bytes' ? 'charts.protoBytes' : 'charts.protoPackets'))}</button>`).join('');
    } else if (this.kind === 'window') {
      options = `<label class="cv-slider">${escapeHtml(t('charts.windowTime'))} <input type="range" data-time min="0" max="1000" step="1" value="1000" aria-label="${escapeHtml(t('charts.windowTime'))}" /></label>`;
    }
    this.bar.innerHTML = `<div class="cv-tabs" role="group">${tabs}</div><div class="cv-options">${options}</div>`;
    void this.draw();
  }

  private async draw(): Promise<void> {
    const token = ++this.token;
    switch (this.kind) {
      case 'seqack': this.drawSeqAck(token); break;
      case 'throughput': await this.drawThroughput(token); break;
      case 'protocols': await this.drawProtocols(token); break;
      case 'window': this.drawWindow(token); break;
    }
  }

  private message(text: string): void {
    this.body.innerHTML = `<div class="empty">${escapeHtml(text)}</div>`;
    this.info.textContent = '';
  }

  private canvas(width: number, height: number) {
    this.body.innerHTML = '';
    const svg = select(this.body).append('svg').attr('class', 'chart').attr('xmlns', NS)
      .attr('width', width).attr('height', height).attr('viewBox', `0 0 ${width} ${height}`)
      .attr('font-family', 'Segoe UI, system-ui, sans-serif');
    return svg;
  }

  // ---------- C3 ----------
  private traceOf(): { trace: TcpTrace; key: string } | null {
    const c = this.deps.connection();
    if (!c || c.transport !== 'tcp') return null;
    const trace = buildTrace(this.deps.events(c.key));
    return trace ? { trace, key: c.key } : null;
  }

  private drawSeqAck(token: number): void {
    const c = this.deps.connection();
    if (!c) return this.message(t('charts.pickConnection'));
    const found = this.traceOf();
    if (!found) return this.message(t('charts.noData'));
    const { trace, key } = found;
    void this.loadSack(key, trace);
    const sack = this.sack.get(key) ?? [];

    const th = theme();
    const { width, height } = sizeOf(this.body);
    const t0 = Math.min(trace.segments[0].t, trace.acks[0]?.t ?? Infinity);
    const sec = (ms: number) => (ms - t0) / 1000;
    const tEnd = Math.max(sec(trace.segments[trace.segments.length - 1].t), sec(trace.acks[trace.acks.length - 1]?.t ?? t0)) || 1;
    const seqMax = max(trace.segments, (s) => s.seq + s.len) ?? 1;
    const x = scaleLinear().domain([0, tEnd * 1.02]).range([M.left, width - M.right]);
    const y = scaleLinear().domain([0, seqMax * 1.04]).nice().range([height - M.bottom, M.top]);

    const svg = this.canvas(width, height);
    this.axes(svg, x, y, th, width, height, t('charts.seqX'), t('charts.seqY'), (v) => formatSeconds(v), (v) => formatBytes(v));

    // Window limit (acked + advertised window): the highest byte the sender may send.
    const limit = trace.acks.map((a) => ({ t: sec(a.t), v: a.ack + a.window }));
    if (limit.length) {
      svg.append('path').attr('fill', 'none').attr('stroke', th.muted).attr('stroke-dasharray', '4 4').attr('stroke-width', 1.2)
        .attr('d', line<{ t: number; v: number }>().x((d) => x(d.t)).y((d) => y(Math.min(d.v, y.domain()[1]))).curve(curveStepAfter)(limit));
    }
    // ACK line.
    svg.append('path').attr('fill', 'none').attr('stroke', th.ack).attr('stroke-width', 2)
      .attr('d', line<{ t: number; v: number }>().x((d) => x(d.t)).y((d) => y(d.v)).curve(curveStepAfter)(trace.acks.map((a) => ({ t: sec(a.t), v: a.ack }))));
    // SACK blocks.
    for (const b of sack) {
      svg.append('rect').attr('x', x(sec(b.t)) - 1.5).attr('width', 3).attr('y', y(b.to)).attr('height', Math.max(1.5, y(b.from) - y(b.to)))
        .attr('fill', th.rst).attr('opacity', 0.85).append('title').text(`SACK ${formatBytes(b.from)}–${formatBytes(b.to)}`);
    }
    // Segments: a bar from seq to seq+len at the time it was sent.
    for (const s of trace.segments) {
      svg.append('rect').attr('x', x(sec(s.t)) - 1.5).attr('width', 3).attr('y', y(s.seq + s.len)).attr('height', Math.max(1.5, y(s.seq) - y(s.seq + s.len)))
        .attr('fill', s.retransmission ? th.retrans : th.handshake)
        .append('title').text(`${s.retransmission ? t('charts.legendRetrans') : t('charts.legendData')}: ${formatBytes(s.seq)} +${s.len} @ ${formatSeconds(sec(s.t))}`);
    }
    // Duplicate ACKs.
    for (const a of trace.acks.filter((q) => q.duplicate)) {
      svg.append('circle').attr('cx', x(sec(a.t))).attr('cy', y(a.ack)).attr('r', 3.2).attr('fill', th.rst).attr('stroke', th.bg);
    }
    this.legend(svg, th, width, [
      [th.handshake, t('charts.legendData')], [th.retrans, t('charts.legendRetrans')], [th.ack, t('charts.legendAck')],
      [th.muted, t('charts.legendLimit')], [th.rst, `${t('charts.legendSack')} / ${t('charts.legendDup')}`],
    ]);
    if (token === this.token) this.info.textContent = t('charts.seqHelp');
  }

  /** SACK blocks live in TCP options of ACK packets: fetch them once per connection (C3). */
  private async loadSack(key: string, trace: TcpTrace): Promise<void> {
    if (this.sackRequested.has(key) || trace.rawBase === null) return;
    this.sackRequested.add(key);
    const events = this.deps.events(key).filter((e) => e.details && !e.details.fromClient === trace.dataFromClient && e.details.flags?.includes('ACK'));
    const numbers = events.flatMap((e) => e.packets.slice(0, 1)).slice(0, 400);
    if (numbers.length === 0) return;
    try {
      const result = await this.deps.fields(numbers, ['tcp.option.sack']);
      const times = new Map(events.map((e) => [String(e.packets[0]), e.t] as const));
      const items = Object.entries(result).flatMap(([n, v]) => (v['tcp.option.sack'] ? [{ t: times.get(n) ?? 0, value: v['tcp.option.sack'] }] : []));
      this.sack.set(key, sackBlocks(items, trace.rawBase));
      this.refresh();
    } catch { /* SACK blocks are an extra: the graph works without them */ }
  }

  // ---------- C4 ----------
  private async drawThroughput(token: number): Promise<void> {
    const c = this.deps.connection();
    if (this.scope === 'connection' && !c) return this.message(t('charts.pickConnection'));
    let data: ThroughputData;
    try { data = await this.deps.throughput(this.scope === 'connection' ? c!.key : null); } catch { return this.message(t('errors.generic')); }
    if (token !== this.token) return;
    const count = data.outbound.length;
    if (count === 0) return this.message(t('charts.noDataYet'));

    const th = theme();
    const { width, height } = sizeOf(this.body);
    const seconds = (i: number) => (i * data.bucketMs) / 1000;
    const rate = (bytes: number) => bitsPerSecond(bytes, data.bucketMs);
    const svg = this.canvas(width, height);
    const x = scaleLinear().domain([0, seconds(count)]).range([M.left, width - M.right]);
    const idx = Array.from({ length: count }, (_, i) => i);

    let top = 1;
    if (this.scope === 'apps') {
      const apps = data.apps;
      const rows = idx.map((i) => Object.fromEntries(apps.map((a) => [a.name, rate(a.bytes[i])])));
      const keys = apps.map((a) => a.name);
      const stacked = stack<Record<string, number>>().keys(keys)(rows);
      top = max(stacked[stacked.length - 1] ?? [], (d) => d[1]) ?? 1;
      const y = scaleLinear().domain([0, top * 1.1]).nice().range([height - M.bottom, M.top]);
      this.axes(svg, x, y, th, width, height, t('charts.windowTime'), '', (v) => formatSeconds(v), (v) => formatRate(v));
      stacked.forEach((layer, k) => {
        svg.append('path').attr('fill', seriesColor(k)).attr('opacity', 0.85)
          .attr('d', area<[number, number] & { data: Record<string, number> }>().x((_, i) => x(seconds(i))).y0((d) => y(d[0])).y1((d) => y(d[1])).curve(curveStepAfter)(layer as never))
          .append('title').text(keys[k]);
      });
      this.legend(svg, th, width, keys.map((k, i) => [seriesColor(i), k] as [string, string]));
    } else {
      const out = data.outbound.map(rate);
      const inn = data.inbound.map(rate);
      top = Math.max(1, ...out, ...inn);
      const y = scaleLinear().domain([0, top * 1.1]).nice().range([height - M.bottom, M.top]);
      this.axes(svg, x, y, th, width, height, t('charts.windowTime'), '', (v) => formatSeconds(v), (v) => formatRate(v));
      const draw = (values: number[], color: string) => {
        svg.append('path').attr('fill', color).attr('opacity', 0.28)
          .attr('d', area<number>().x((_, i) => x(seconds(i))).y0(y(0)).y1((d) => y(d)).curve(curveStepAfter)(values));
        svg.append('path').attr('fill', 'none').attr('stroke', color).attr('stroke-width', 1.8)
          .attr('d', line<number>().x((_, i) => x(seconds(i))).y((d) => y(d)).curve(curveStepAfter)(values));
      };
      draw(inn, th.ack);
      draw(out, th.handshake);
      this.legend(svg, th, width, [[th.handshake, t('charts.out')], [th.ack, t('charts.in')]]);
    }
    this.info.textContent = `${t('charts.peak', { rate: formatRate(top) })} · ${t('charts.bucket', { ms: data.bucketMs >= 1000 ? `${data.bucketMs / 1000} s` : `${data.bucketMs} ms` })}`;
  }

  // ---------- C7 ----------
  private async drawProtocols(token: number): Promise<void> {
    let shares: ProtocolShare[];
    try { shares = await this.deps.protocols(); } catch { return this.message(t('errors.generic')); }
    if (token !== this.token) return;
    if (shares.length === 0) return this.message(t('charts.noDataYet'));
    const by = this.protocolBy;
    const value = (s: ProtocolShare) => s[by];
    const total = shares.reduce((sum, s) => sum + value(s), 0) || 1;
    // Keep the chart readable: the 8 biggest, the rest as "other".
    const sorted = [...shares].sort((a, b) => value(b) - value(a));
    const shown = sorted.slice(0, 8);
    const rest = sorted.slice(8);
    if (rest.length) shown.push({ protocol: '…', packets: rest.reduce((s, r) => s + r.packets, 0), bytes: rest.reduce((s, r) => s + r.bytes, 0) });

    const th = theme();
    const { width, height } = sizeOf(this.body);
    const svg = this.canvas(width, height);
    const radius = Math.min(height - 60, width * 0.4) / 2;
    const cx = Math.max(radius + 30, width * 0.28);
    const cy = height / 2;
    const slices = pie<ProtocolShare>().sort(null).value(value)(shown);
    const path = arc<(typeof slices)[number]>().innerRadius(radius * 0.58).outerRadius(radius).padAngle(0.012).cornerRadius(3);
    const g = svg.append('g').attr('transform', `translate(${cx} ${cy})`);
    slices.forEach((s, i) => {
      g.append('path').attr('d', path(s)!).attr('fill', seriesColor(i))
        .append('title').text(`${s.data.protocol}: ${formatNumber(s.data.packets)} · ${formatBytes(s.data.bytes)}`);
    });
    g.append('text').attr('text-anchor', 'middle').attr('y', -2).attr('font-size', 22).attr('font-weight', 700).attr('fill', th.text)
      .text(by === 'bytes' ? formatBytes(total) : formatNumber(total));
    g.append('text').attr('text-anchor', 'middle').attr('y', 18).attr('font-size', 12).attr('fill', th.muted).text(t(by === 'bytes' ? 'charts.protoBytes' : 'charts.protoPackets'));

    const lx = cx + radius + 40;
    shown.forEach((s, i) => {
      const y = cy - (shown.length * 26) / 2 + i * 26;
      svg.append('rect').attr('x', lx).attr('y', y - 10).attr('width', 12).attr('height', 12).attr('rx', 3).attr('fill', seriesColor(i));
      svg.append('text').attr('x', lx + 20).attr('y', y).attr('fill', th.text).attr('font-size', 13).text(s.protocol);
      svg.append('text').attr('x', lx + 170).attr('y', y).attr('fill', th.muted).attr('font-size', 12).attr('text-anchor', 'end')
        .text(`${((value(s) / total) * 100).toFixed(value(s) / total < 0.1 ? 1 : 0)}%`);
      svg.append('text').attr('x', lx + 260).attr('y', y).attr('fill', th.muted).attr('font-size', 12).attr('text-anchor', 'end')
        .text(by === 'bytes' ? formatBytes(s.bytes) : formatNumber(s.packets));
    });
    this.info.textContent = t('charts.protoTotal', { packets: formatNumber(shares.reduce((s, r) => s + r.packets, 0)), bytes: formatBytes(shares.reduce((s, r) => s + r.bytes, 0)) });
  }

  // ---------- C8 ----------
  private drawWindow(token: number): void {
    const c = this.deps.connection();
    if (!c) return this.message(t('charts.pickConnection'));
    const found = this.traceOf();
    if (!found) return this.message(t('charts.noData'));
    const { trace } = found;
    const start = trace.segments[0].t;
    const end = Math.max(trace.segments[trace.segments.length - 1].t, trace.acks[trace.acks.length - 1]?.t ?? start);
    const slider = this.bar.querySelector<HTMLInputElement>('[data-time]');
    const fraction = slider ? Number(slider.value) / 1000 : 1;
    // A moved slider wins; otherwise the playhead of the timeline (G2) decides.
    const head = this.deps.playhead();
    const time = slider && this.windowTime !== null ? start + (end - start) * fraction : head ?? end;
    const state = windowAt(trace, Math.min(Math.max(time, start), end));
    const cells = windowCells(state, 28);

    const th = theme();
    const { width, height } = sizeOf(this.body, 480, 220);
    const svg = this.canvas(width, height);
    const colors = { acked: th.ack, inflight: th.handshake, sendable: th.panel, outside: th.border } as const;
    const cell = Math.min(54, (width - 40) / cells.length);
    const x0 = (width - cell * cells.length) / 2;
    const y0 = height / 2 - cell / 2;

    cells.forEach((c2, i) => {
      const g = svg.append('g').attr('transform', `translate(${x0 + i * cell} ${y0})`);
      g.append('rect').attr('width', cell - 3).attr('height', cell - 3).attr('rx', 5).attr('fill', colors[c2.kind])
        .attr('stroke', c2.kind === 'sendable' ? th.accent : 'none').attr('stroke-width', 1.5).attr('opacity', c2.kind === 'outside' ? 0.6 : 1)
        .append('title').text(`${formatBytes(c2.seq)} · ${t(`charts.cell${c2.kind[0].toUpperCase()}${c2.kind.slice(1)}`)}`);
      if (cell >= 30) g.append('text').attr('x', (cell - 3) / 2).attr('y', (cell - 3) / 2 + 4).attr('text-anchor', 'middle').attr('font-size', 10).attr('fill', th.text).attr('opacity', 0.8).text(String(Math.round(c2.seq / Math.max(1, trace.mss))));
    });
    // Window bracket above the cells.
    const first = cells[0].seq;
    const px = (seq: number) => x0 + ((seq - first) / Math.max(1, trace.mss)) * cell;
    const ackX = px(state.acked);
    const limitX = Math.min(px(state.limit), x0 + cells.length * cell);
    if (state.window > 0 && limitX > ackX) {
      svg.append('path').attr('d', `M${ackX} ${y0 - 14} V${y0 - 22} H${limitX - 3} V${y0 - 14}`).attr('fill', 'none').attr('stroke', th.accent).attr('stroke-width', 2);
      svg.append('text').attr('x', (ackX + limitX) / 2).attr('y', y0 - 30).attr('text-anchor', 'middle').attr('font-size', 12).attr('fill', th.accent).text(`${t('charts.windowTitle')}: ${formatBytes(state.window)}`);
    }
    this.legend(svg, th, width, [
      [th.ack, t('charts.cellAcked')], [th.handshake, t('charts.cellInflight')], [th.accent, t('charts.cellSendable')], [th.border, t('charts.cellOutside')],
    ]);
    if (token === this.token) {
      this.info.innerHTML = `${escapeHtml(t('charts.windowNumbers', {
        acked: formatBytes(state.acked), sent: formatBytes(state.sent), inflight: formatNumber(Math.max(0, state.sent - state.acked)),
        window: formatNumber(state.window), mss: formatNumber(state.mss),
      }))}<br><span class="muted">${escapeHtml(t('charts.windowEstimated'))} ${escapeHtml(t('charts.windowHelp'))}</span>`;
    }
  }

  // ---------- shared drawing ----------
  private axes(
    svg: ReturnType<ChartsView['canvas']>, x: ScaleLinear<number, number>, y: ScaleLinear<number, number>, th: ReturnType<typeof theme>,
    width: number, height: number, xLabel: string, yLabel: string, fx: (v: number) => string, fy: (v: number) => string,
  ): void {
    const gx = svg.append('g').attr('transform', `translate(0 ${height - M.bottom})`)
      .call(axisBottom(x).ticks(Math.max(3, Math.floor(width / 110))).tickFormat((v) => fx(Number(v))) as never);
    styleAxis(gx as never, th);
    const gy = svg.append('g').attr('transform', `translate(${M.left} 0)`)
      .call(axisLeft(y).ticks(Math.max(3, Math.floor(height / 60))).tickFormat((v) => fy(Number(v))) as never);
    styleAxis(gy as never, th);
    // Light horizontal grid.
    svg.append('g').selectAll('line').data(y.ticks(Math.max(3, Math.floor(height / 60)))).join('line')
      .attr('x1', M.left).attr('x2', width - M.right).attr('y1', (d: number) => y(d)).attr('y2', (d: number) => y(d)).attr('stroke', th.border).attr('opacity', 0.35);
    svg.append('text').attr('x', width - M.right).attr('y', height - 6).attr('text-anchor', 'end').attr('fill', th.muted).attr('font-size', 11).text(xLabel);
    if (yLabel) svg.append('text').attr('x', 8).attr('y', 12).attr('fill', th.muted).attr('font-size', 11).text(yLabel);
  }

  private legend(svg: ReturnType<ChartsView['canvas']>, th: ReturnType<typeof theme>, width: number, items: [string, string][]): void {
    let x = M.left + 10;
    const y = 14;
    for (const [color, label] of items) {
      svg.append('rect').attr('x', x).attr('y', y - 9).attr('width', 11).attr('height', 11).attr('rx', 3).attr('fill', color);
      const text = svg.append('text').attr('x', x + 16).attr('y', y).attr('fill', th.muted).attr('font-size', 11.5).text(label);
      x += 16 + ((text.node() as SVGTextElement | null)?.getComputedTextLength?.() ?? label.length * 6.2) + 16;
      if (x > width - 80) break;
    }
  }
}
