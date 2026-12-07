// "Ağ grafiği" tab (C6): this computer in the middle, applications around it, servers on the
// outside, laid out with a D3 force simulation. Click a node for details; drag to rearrange.
import { drag } from 'd3-drag';
import { forceCenter, forceCollide, forceLink, forceManyBody, forceRadial, forceSimulation, type Simulation, type SimulationLinkDatum, type SimulationNodeDatum } from 'd3-force';
import { select } from 'd3-selection';
import { t } from '../i18n';
import { escapeHtml, formatBytes, formatNumber } from '../format';
import type { Graph, GraphLink, GraphNode } from '../graph';
import { NS, sizeOf, theme } from './chartKit';

type SimNode = GraphNode & SimulationNodeDatum;
type SimLink = SimulationLinkDatum<SimNode> & { bytes: number };

export class GraphView {
  private graph: Graph = { nodes: [], links: [], hiddenServers: 0 };
  private readonly positions = new Map<string, { x: number; y: number; fx?: number | null; fy?: number | null }>();
  private simulation: Simulation<SimNode, SimLink> | null = null;
  private selected: string | null = null;
  private visible = false;
  private reduced = false;
  private readonly body: HTMLElement;
  private readonly info: HTMLElement;

  constructor(host: HTMLElement, private readonly source: () => Graph) {
    host.classList.add('graph-view');
    host.innerHTML = `<div class="gv-bar"><button type="button" class="ghost" data-reset></button></div><div class="gv-body"></div><div class="gv-info"></div>`;
    this.body = host.querySelector('.gv-body')!;
    this.info = host.querySelector('.gv-info')!;
    const reset = host.querySelector<HTMLButtonElement>('[data-reset]')!;
    reset.addEventListener('click', () => { this.positions.clear(); this.draw(); });
    this.reset = reset;
    new ResizeObserver(() => { if (this.visible) this.draw(); }).observe(this.body);
  }

  private readonly reset: HTMLButtonElement;

  /** H6: fewer ticks and a calmer simulation. */
  setReduced(reduced: boolean): void {
    this.reduced = reduced;
  }

  setVisible(visible: boolean): void {
    this.visible = visible;
    if (visible) this.refresh(); else this.simulation?.stop();
  }

  refresh(): void {
    if (!this.visible) return;
    this.graph = this.source();
    this.draw();
  }

  svg(): SVGSVGElement | null {
    return this.body.querySelector<SVGSVGElement>('svg.chart');
  }

  exportName(): string {
    return 'network-graph';
  }

  private draw(): void {
    this.simulation?.stop();
    this.reset.textContent = t('graph.reset');
    const g = this.graph;
    if (g.nodes.length <= 1) {
      this.body.innerHTML = `<div class="empty">${escapeHtml(t('graph.empty'))}</div>`;
      this.info.textContent = '';
      return;
    }
    const th = theme();
    const { width, height } = sizeOf(this.body, 480, 320);
    const maxBytes = Math.max(1, ...g.nodes.filter((n) => n.kind !== 'self').map((n) => n.bytes));
    const radius = (n: GraphNode) => (n.kind === 'self' ? 24 : 5 + 14 * Math.sqrt(n.bytes / maxBytes));
    const color = (n: GraphNode) => (n.kind === 'self' ? th.ack : n.kind === 'app' ? th.accent : th.fin);

    const nodes: SimNode[] = g.nodes.map((n) => {
      const p = this.positions.get(n.id);
      return { ...n, x: p?.x ?? width / 2 + (Math.random() - 0.5) * 80, y: p?.y ?? height / 2 + (Math.random() - 0.5) * 80, fx: p?.fx ?? null, fy: p?.fy ?? null };
    });
    const self = nodes.find((n) => n.kind === 'self')!;
    self.fx = width / 2;
    self.fy = height / 2;
    const links: SimLink[] = g.links.map((l: GraphLink) => ({ source: l.source, target: l.target, bytes: l.bytes }));

    this.body.innerHTML = '';
    const svg = select(this.body).append('svg').attr('class', 'chart').attr('xmlns', NS).attr('width', width).attr('height', height)
      .attr('viewBox', `0 0 ${width} ${height}`).attr('font-family', 'Segoe UI, system-ui, sans-serif');
    svg.append('rect').attr('width', width).attr('height', height).attr('fill', th.panel);

    const linkSel = svg.append('g').attr('stroke', th.muted).attr('stroke-opacity', 0.45).selectAll('line').data(links).join('line')
      .attr('stroke-width', (l) => 0.8 + 3.5 * Math.sqrt(l.bytes / maxBytes));
    const nodeSel = svg.append('g').selectAll<SVGGElement, SimNode>('g').data(nodes).join('g').attr('cursor', 'pointer');
    nodeSel.append('circle').attr('r', radius).attr('fill', color).attr('fill-opacity', 0.85).attr('stroke', (n) => (n.id === this.selected ? th.text : th.bg)).attr('stroke-width', (n) => (n.id === this.selected ? 3 : 1.5));
    nodeSel.append('title').text((n) => t('graph.node', { label: n.label, connections: n.connections, bytes: formatBytes(n.bytes) }));
    nodeSel.filter((n) => n.kind !== 'server' || radius(n) > 9).append('text').attr('text-anchor', 'middle').attr('dy', (n) => radius(n) + 13)
      .attr('font-size', 11.5).attr('fill', th.text).attr('paint-order', 'stroke').attr('stroke', th.panel).attr('stroke-width', 3).text((n) => (n.label.length > 26 ? `${n.label.slice(0, 25)}…` : n.label));
    nodeSel.on('click', (_, n) => { this.selected = n.id; this.draw(); this.showInfo(n); });

    const simulation = forceSimulation<SimNode>(nodes)
      .force('link', forceLink<SimNode, SimLink>(links).id((n) => n.id).distance((l) => ((l.target as SimNode).kind === 'app' ? 110 : 90)).strength(0.7))
      .force('charge', forceManyBody<SimNode>().strength((n) => (n.kind === 'server' ? -60 : -260)))
      .force('collide', forceCollide<SimNode>().radius((n) => radius(n) + 6))
      .force('radial', forceRadial<SimNode>((n) => (n.kind === 'self' ? 0 : n.kind === 'app' ? Math.min(width, height) * 0.2 : Math.min(width, height) * 0.4), width / 2, height / 2).strength(0.35))
      .force('center', forceCenter(width / 2, height / 2).strength(0.05))
      .alphaDecay(this.reduced ? 0.12 : 0.04);
    this.simulation = simulation;

    const place = () => {
      linkSel.attr('x1', (l) => (l.source as SimNode).x ?? 0).attr('y1', (l) => (l.source as SimNode).y ?? 0)
        .attr('x2', (l) => (l.target as SimNode).x ?? 0).attr('y2', (l) => (l.target as SimNode).y ?? 0);
      nodeSel.attr('transform', (n) => `translate(${Math.max(20, Math.min(width - 20, n.x ?? 0))} ${Math.max(20, Math.min(height - 20, n.y ?? 0))})`);
      for (const n of nodes) this.positions.set(n.id, { x: n.x ?? 0, y: n.y ?? 0, fx: n.kind === 'self' ? null : n.fx, fy: n.kind === 'self' ? null : n.fy });
    };
    simulation.on('tick', place);
    place();

    nodeSel.call(drag<SVGGElement, SimNode>()
      .on('start', (e, n) => { if (!e.active) simulation.alphaTarget(0.25).restart(); n.fx = n.x; n.fy = n.y; })
      .on('drag', (e, n) => { n.fx = e.x; n.fy = e.y; })
      .on('end', (e, n) => { if (!e.active) simulation.alphaTarget(0); if (n.kind !== 'self') { /* stays where it was dropped */ } }) as never);

    const selected = nodes.find((n) => n.id === this.selected);
    if (selected) this.showInfo(selected);
    else this.info.textContent = `${t('graph.help')} ${g.hiddenServers ? t('graph.hidden', { count: g.hiddenServers }) : ''}`.trim();
  }

  private showInfo(n: GraphNode): void {
    const kind = n.kind === 'app' ? t('graph.kindApp') : n.kind === 'server' ? t('graph.kindServer') : t('graph.kindSelf');
    this.info.innerHTML = `<strong>${escapeHtml(n.label)}</strong> <span class="muted">(${escapeHtml(kind)}${n.country ? `, ${escapeHtml(n.country)}` : ''})</span> · ${escapeHtml(t('map.connections'))}: ${formatNumber(n.connections)} · ${formatBytes(n.bytes)}`;
  }
}
