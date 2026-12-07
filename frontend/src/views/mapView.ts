// "Harita" tab (C5): where this computer's connections go, by country, drawn on an offline
// Natural Earth map. Country comes from the offline DB-IP database; private and local
// addresses are never placed on the map.
import { geoCentroid, geoNaturalEarth1, geoPath, geoGraticule10 } from 'd3-geo';
import { select } from 'd3-selection';
import { zoom, zoomIdentity, type D3ZoomEvent } from 'd3-zoom';
import { feature } from 'topojson-client';
import type { Topology } from 'topojson-specification';
import countriesTopology from 'world-atlas/countries-110m.json';
import { ALPHA2_TO_NUMERIC } from '../data/countryCodes';
import { t, language as getLanguage } from '../i18n';
import { escapeHtml, formatBytes, formatNumber } from '../format';
import { NS, sizeOf, theme } from './chartKit';

export interface CountryStats {
  code: string;
  sent: number;
  received: number;
  connections: number;
  packets: number;
  apps: string[];
  hosts: { address: string; domain: string | null; bytes: number }[];
}

export interface GeoMapData {
  available: boolean;
  countries: CountryStats[];
  local: { connections: number; bytes: number };
  unknown: { connections: number; bytes: number };
}

interface CountryFeature {
  type: 'Feature';
  id?: string | number;
  properties: { name?: string };
  geometry: GeoJSON.Geometry;
}

const NUMERIC_TO_ALPHA2: Record<string, string> = Object.fromEntries(Object.entries(ALPHA2_TO_NUMERIC).map(([a, n]) => [n, a]));

export function countryName(code: string, language: string): string {
  try {
    return new Intl.DisplayNames([language], { type: 'region' }).of(code) ?? code;
  } catch {
    return code;
  }
}

/** Region of the browser language ("tr-TR" → "TR"): the best guess of where this computer is. */
export function homeRegion(locale: string): string | null {
  const m = /[-_]([A-Za-z]{2})\b/.exec(locale);
  return m ? m[1].toUpperCase() : null;
}

export class MapView {
  private data: GeoMapData | null = null;
  private selected: string | null = null;
  private fancy = true;
  private readonly body: HTMLElement;
  private readonly info: HTMLElement;
  private visible = false;
  private transform = zoomIdentity;
  private readonly features: CountryFeature[];

  constructor(host: HTMLElement, private readonly load: () => Promise<GeoMapData>) {
    host.classList.add('map-view');
    host.innerHTML = `<div class="mv-body"></div><div class="mv-info"></div>`;
    this.body = host.querySelector('.mv-body')!;
    this.info = host.querySelector('.mv-info')!;
    const topology = countriesTopology as unknown as Topology;
    this.features = (feature(topology, topology.objects.countries as never) as unknown as { features: CountryFeature[] }).features;
    new ResizeObserver(() => { if (this.visible) this.draw(); }).observe(this.body);
  }

  /** H6: the simplified map has no graticule and straight, static lines. */
  setFancy(fancy: boolean): void {
    this.fancy = fancy;
    this.draw();
  }

  setVisible(visible: boolean): void {
    this.visible = visible;
    if (visible) void this.refresh();
  }

  async refresh(): Promise<void> {
    if (!this.visible) return;
    try { this.data = await this.load(); } catch { this.data = null; }
    this.draw();
  }

  svg(): SVGSVGElement | null {
    return this.body.querySelector<SVGSVGElement>('svg.chart');
  }

  exportName(): string {
    return 'map';
  }

  private draw(): void {
    if (!this.visible) return;
    const data = this.data;
    if (!data) { this.body.innerHTML = `<div class="empty">${escapeHtml(t('charts.noDataYet'))}</div>`; return; }
    const th = theme();
    const { width, height } = sizeOf(this.body, 480, 300);
    const projection = geoNaturalEarth1().fitSize([width, height], { type: 'Sphere' });
    const path = geoPath(projection);
    const byCode = new Map(data.countries.map((c) => [c.code, c]));
    const maxBytes = Math.max(1, ...data.countries.map((c) => c.sent + c.received));
    const centroid = (code: string): [number, number] | null => {
      const f = this.features.find((x) => String(x.id).padStart(3, '0') === ALPHA2_TO_NUMERIC[code]);
      return f ? (geoCentroid(f as never) as [number, number]) : null;
    };
    const home = homeRegion(navigator.language);
    const homePoint = (home && centroid(home)) || ([0, 20] as [number, number]);

    this.body.innerHTML = '';
    const svg = select(this.body).append('svg').attr('class', 'chart').attr('xmlns', NS).attr('width', width).attr('height', height)
      .attr('viewBox', `0 0 ${width} ${height}`).attr('font-family', 'Segoe UI, system-ui, sans-serif');
    svg.append('rect').attr('width', width).attr('height', height).attr('fill', th.panel);
    const g = svg.append('g');
    g.append('path').attr('d', path({ type: 'Sphere' })!).attr('fill', th.bg).attr('stroke', th.border);
    if (this.fancy) g.append('path').attr('d', path(geoGraticule10())!).attr('fill', 'none').attr('stroke', th.border).attr('opacity', 0.35).attr('stroke-width', 0.5);

    const countries = g.append('g');
    for (const f of this.features) {
      const code = NUMERIC_TO_ALPHA2[String(f.id).padStart(3, '0')];
      const stats = code ? byCode.get(code) : undefined;
      const weight = stats ? (stats.sent + stats.received) / maxBytes : 0;
      const el = countries.append('path').attr('d', path(f as never)!)
        .attr('fill', stats ? th.accent : th.border).attr('fill-opacity', stats ? 0.3 + 0.6 * Math.sqrt(weight) : 0.35)
        .attr('stroke', th.bg).attr('stroke-width', 0.5)
        .attr('class', stats ? 'mv-country has-data' : 'mv-country');
      el.append('title').text(code ? countryName(code, getLanguage()) : f.properties.name ?? '');
      if (stats) el.attr('data-code', code).attr('cursor', 'pointer').on('click', () => { this.selected = code; this.draw(); this.showInfo(); });
    }

    // Connection lines from this computer to each country (width ~ data amount).
    const lines = g.append('g').attr('fill', 'none').attr('pointer-events', 'none');
    const dots = g.append('g');
    for (const c of data.countries) {
      const to = centroid(c.code);
      if (!to) continue;
      const w = 0.8 + 3.2 * Math.sqrt((c.sent + c.received) / maxBytes);
      // d3 draws a LineString along the great circle: the realistic "curved" route.
      const geometry = { type: 'LineString', coordinates: [homePoint, to] } as GeoJSON.LineString;
      const selected = c.code === this.selected;
      const route = lines.append('path').attr('d', path(geometry)!).attr('stroke', selected ? th.retrans : th.accent).attr('stroke-width', w).attr('opacity', selected ? 0.95 : 0.6)
        .attr('stroke-linecap', 'round');
      // Simplified map (H6): no moving dashes.
      if (this.fancy) route.attr('stroke-dasharray', '6 5').attr('class', 'mv-flow');
      const p = projection(to);
      if (p) dots.append('circle').attr('cx', p[0]).attr('cy', p[1]).attr('r', 3 + 3 * Math.sqrt((c.sent + c.received) / maxBytes)).attr('fill', selected ? th.retrans : th.accent).attr('stroke', th.bg);
    }
    const hp = projection(homePoint);
    if (hp) {
      dots.append('circle').attr('cx', hp[0]).attr('cy', hp[1]).attr('r', 6).attr('fill', th.ack).attr('stroke', th.bg).attr('stroke-width', 2)
        .append('title').text(t('map.home'));
    }
    svg.append('text').attr('x', 10).attr('y', height - 10).attr('font-size', 11).attr('fill', th.muted).text(t('map.attribution'));

    // Zoom and pan (the exported SVG keeps the current view).
    const zoomBehavior = zoom<SVGSVGElement, unknown>().scaleExtent([1, 8]).translateExtent([[0, 0], [width, height]])
      .on('zoom', (e: D3ZoomEvent<SVGSVGElement, unknown>) => { this.transform = e.transform; g.attr('transform', e.transform.toString()); });
    svg.call(zoomBehavior as never);
    svg.call(zoomBehavior.transform as never, this.transform);

    if (!data.available) {
      this.info.innerHTML = `<span class="warn">${escapeHtml(t('map.noDatabase'))}</span>`;
    } else if (data.countries.length === 0) {
      this.info.textContent = t('map.empty');
    } else {
      this.showInfo();
    }
  }

  private showInfo(): void {
    const data = this.data;
    if (!data) return;
    const notes: string[] = [];
    if (data.local.connections) notes.push(t('map.localTraffic', { count: formatNumber(data.local.connections) }));
    if (data.unknown.connections) notes.push(t('map.unknownTraffic', { count: formatNumber(data.unknown.connections) }));
    const c = data.countries.find((x) => x.code === this.selected);
    if (!c) {
      this.info.innerHTML = `${escapeHtml(t('map.countries', { count: data.countries.length }))} · ${escapeHtml(t('map.details'))}${notes.length ? `<br><span class="muted">${escapeHtml(notes.join(' · '))}</span>` : ''}`;
      return;
    }
    const hosts = c.hosts.map((h) => `${escapeHtml(h.domain ?? h.address)} <span class="muted">(${formatBytes(h.bytes)})</span>`).join(', ');
    this.info.innerHTML = `<strong>${escapeHtml(countryName(c.code, getLanguage()))}</strong> · ${escapeHtml(t('map.sent'))}: ${formatBytes(c.sent)} · ${escapeHtml(t('map.received'))}: ${formatBytes(c.received)} · ${escapeHtml(t('map.connections'))}: ${formatNumber(c.connections)}
      ${c.apps.length ? `<br>${escapeHtml(t('map.apps'))}: ${escapeHtml(c.apps.join(', '))}` : ''}<br>${escapeHtml(t('map.hosts'))}: ${hosts}${notes.length ? `<br><span class="muted">${escapeHtml(notes.join(' · '))}</span>` : ''}`;
  }
}
