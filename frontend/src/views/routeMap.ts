// Traceroute route on a small world map: this computer's country, then the countries the hops
// went through, in order. Country level only: a hop's country comes from the offline GeoIP file.
import { geoCentroid, geoNaturalEarth1, geoPath } from 'd3-geo';
import { feature } from 'topojson-client';
import type { Topology } from 'topojson-specification';
import countriesTopology from 'world-atlas/countries-110m.json';
import { ALPHA2_TO_NUMERIC } from '../data/countryCodes';
import { escapeHtml } from '../format';
import { homeRegion } from './mapView';

type Feature = { id?: string | number; geometry: GeoJSON.Geometry };

let features: Feature[] | null = null;
function allFeatures(): Feature[] {
  if (!features) {
    const topology = countriesTopology as unknown as Topology;
    features = (feature(topology, topology.objects.countries as never) as unknown as { features: Feature[] }).features;
  }

  return features;
}

function centroid(code: string): [number, number] | null {
  const numeric = ALPHA2_TO_NUMERIC[code];
  const f = numeric ? allFeatures().find((x) => String(x.id).padStart(3, '0') === numeric) : undefined;
  return f ? (geoCentroid(f as never) as [number, number]) : null;
}

/** Points of the route in order: home first, then each country once per change. */
export function routePoints(countries: readonly string[], home: string | null): { code: string; point: [number, number] }[] {
  const chain = [...(home ? [home] : []), ...countries].filter((c, i, all) => c !== all[i - 1]);
  const points: { code: string; point: [number, number] }[] = [];
  for (const code of chain) {
    const point = centroid(code);
    if (point) points.push({ code, point });
  }

  return points;
}

/** SVG markup for the route; empty string when fewer than one point can be placed. */
export function routeMapSvg(countries: readonly string[], locale: string = navigator.language, width = 560, height = 300): string {
  const points = routePoints(countries, homeRegion(locale));
  if (points.length === 0) return '';
  const projection = geoNaturalEarth1().fitSize([width, height], { type: 'Sphere' });
  const path = geoPath(projection);
  const land = allFeatures().map((f) => `<path d="${path(f as never) ?? ''}" />`).join('');
  const legs = points.slice(1).map((p, i) => {
    const line: GeoJSON.LineString = { type: 'LineString', coordinates: [points[i].point, p.point] };
    return `<path d="${path(line) ?? ''}" class="rm-leg" />`;
  }).join('');
  const dots = points.map((p, i) => {
    const xy = projection(p.point);
    if (!xy) return '';
    return `<g transform="translate(${xy[0].toFixed(1)} ${xy[1].toFixed(1)})"><circle r="9" class="rm-dot${i === 0 ? ' rm-home' : ''}" /><text y="3.5" text-anchor="middle" class="rm-num">${i === 0 ? 'H' : i}</text><title>${escapeHtml(p.code)}</title></g>`;
  }).join('');
  return `<svg class="route-map" viewBox="0 0 ${width} ${height}" role="img" xmlns="http://www.w3.org/2000/svg"><rect width="${width}" height="${height}" class="rm-sea" /><g class="rm-land">${land}</g>${legs}${dots}</svg>`;
}
