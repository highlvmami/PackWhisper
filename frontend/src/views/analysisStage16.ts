// Stage 16 analysis pages: story (12), timeline (13), latency (14), TCP diagnosis (15), TLS report (16), DNS report (17).
// Pure functions from data to HTML; the click handling stays in AnalysisView (data-packet, data-connection, data-filter).
import { escapeHtml, formatBytes, formatNumber } from '../format';
import { t } from '../i18n';
import type * as A from '../analysisTypes';
import { IO_MAX_SERIES, type IoGraph } from '../ioGraph';

const e = escapeHtml;
const empty = (): string => `<div class="empty">${e(t('an.noData'))}</div>`;
const intro = (key: string): string => `<p class="an-intro">${e(t(key))}</p>`;
const ms = (v: number | null | undefined): string => (v == null ? '-' : `${v < 10 ? v.toFixed(1) : Math.round(v)} ms`);
const badge = (severity: string, text: string): string => `<span class="badge ${severity === 'error' ? 'bad' : severity === 'warning' ? 'warn' : ''}">${e(text)}</span>`;
const connLink = (key: string, label: string): string => `<button type="button" class="link" data-connection="${e(key)}">${e(label)}</button>`;

export function storyHtml(r: A.StoryResult): string {
  if (r.verdict === 'empty' || r.items.length === 0) return empty();
  const items = r.items.map((i) => {
    const args: Record<string, string | number> = { ...i.values };
    if (i.values.bytes) args.bytes = formatBytes(Number(i.values.bytes));
    return `<article class="an-card an-${e(i.severity)}"><div><p>${e(t(`an.story.item.${i.key}`, args))}</p>
      ${i.filter ? `<p class="an-meta"><button type="button" class="link" data-filter="${e(i.filter)}">${e(t('an.story.show'))}</button></p>` : ''}</div></article>`;
  }).join('');
  return `${intro('an.story.intro')}<h3 class="an-verdict">${e(t(`an.story.verdict.${r.verdict}`))}</h3>${items}`;
}

export function timelineHtml(r: A.TimelineResult): string {
  if (r.buckets.length === 0) return empty();
  const max = Math.max(1, ...r.buckets.map((b) => b.packets));
  const w = 12, h = 90;
  const bars = r.buckets.map((b, i) => {
    const bh = Math.max(b.packets ? 2 : 0, Math.round((b.packets / max) * h));
    const title = t('an.timeline.bucket', { packets: formatNumber(b.packets), bytes: formatBytes(b.bytes), problems: b.problems });
    return `<g><title>${e(title)}</title><rect x="${i * w}" y="${h - bh}" width="${w - 1}" height="${bh}" fill="${b.problems ? 'var(--c-retrans)' : 'var(--c-ack)'}"/></g>`;
  }).join('');
  const marks = r.marks.slice(0, 200).map((m) =>
    `<tr class="${m.problem ? 'row-problem' : ''}"><td class="num">${e(((m.time - r.startMs) / 1000).toFixed(2))} s</td><td>${e(m.kind)}</td><td>${e(m.summary)}</td>
     <td>${m.packet ? `<button type="button" class="link" data-packet="${m.packet}">#${m.packet}</button>` : ''}</td></tr>`).join('');
  return `${intro('an.timeline.intro')}<svg class="an-timeline" viewBox="0 0 ${r.buckets.length * w} ${h}" role="img" aria-label="${e(t('an.sections.timeline'))}" preserveAspectRatio="none" style="width:100%;height:120px">${bars}</svg>
    <table class="an-table"><thead><tr><th>${e(t('an.timeline.time'))}</th><th>${e(t('an.timeline.kind'))}</th><th>${e(t('an.timeline.what'))}</th><th></th></tr></thead><tbody>${marks}</tbody></table>`;
}

export function latencyHtml(r: A.AppLatencyResult): string {
  if (r.rows.length === 0) return empty();
  const rows = r.rows.map((x) => {
    const top = Math.max(1, ...x.histogram);
    const spark = x.histogram.map((c, i) => `<rect x="${i * 7}" y="${16 - Math.round((c / top) * 16)}" width="6" height="${Math.round((c / top) * 16)}" fill="var(--c-ack)"/>`).join('');
    return `<tr><td>${e(x.group)}</td><td>${e(t(`an.latency.metric.${x.metric}`))}</td><td class="num">${x.count}</td>
      <td class="num">${ms(x.p50Ms)}</td><td class="num">${ms(x.p90Ms)}</td><td class="num">${ms(x.p99Ms)}</td><td class="num">${ms(x.maxMs)}</td>
      <td><svg width="${x.histogram.length * 7}" height="16" aria-hidden="true">${spark}</svg></td></tr>`;
  }).join('');
  const bounds = r.boundsMs.map((b) => `${b} ms`).join(', ');
  return `${intro('an.latency.intro')}<table class="an-table"><thead><tr><th>${e(t('an.latency.group'))}</th><th>${e(t('an.latency.metricHead'))}</th><th class="num">${e(t('an.latency.count'))}</th>
    <th class="num">p50</th><th class="num">p90</th><th class="num">p99</th><th class="num">max</th><th>${e(t('an.latency.histogram'))}</th></tr></thead><tbody>${rows}</tbody></table>
    <p class="an-meta">${e(t('an.latency.bounds', { bounds }))}</p>`;
}

export function tcpHtml(list: A.TcpDiagnosisRow[]): string {
  const shown = list.filter((r) => r.findings.length > 0);
  if (list.length === 0) return empty();
  if (shown.length === 0) return `${intro('an.tcp.intro')}<div class="empty">${e(t('an.tcp.clean'))}</div>`;
  const rows = shown.map((r) => `<tr><td>${connLink(r.connection, r.host || r.remote)}</td><td class="num">${formatNumber(r.dataSegments)}</td>
    <td class="num">${ms(r.rttMedianMs)}</td><td class="num">${r.mss ?? '-'}</td>
    <td>${r.findings.map((f) => `<div>${badge(f.severity, t(`an.tcp.finding.${f.key}`))} <span class="an-meta">${e(f.detail)}</span>
      ${f.packets[0] ? `<button type="button" class="link" data-packet="${f.packets[0]}">#${f.packets[0]}</button>` : ''}</div>`).join('')}</td></tr>`).join('');
  return `${intro('an.tcp.intro')}<table class="an-table"><thead><tr><th>${e(t('an.tcp.connection'))}</th><th class="num">${e(t('an.tcp.segments'))}</th><th class="num">RTT</th><th class="num">MSS</th><th>${e(t('an.tcp.findings'))}</th></tr></thead><tbody>${rows}</tbody></table>`;
}

export function tlsHtml(r: A.TlsReportResult): string {
  if (r.rows.length === 0) return empty();
  const counts = (title: string, list: { name: string; count: number }[]): string =>
    `<div><h4>${e(title)}</h4><ul>${list.map((c) => `<li>${e(c.name)}: ${c.count}</li>`).join('')}</ul></div>`;
  const rows = r.rows.map((x) => {
    const c = x.certificate;
    const cert = c ? `${e(c.subject)}<br><span class="an-meta">${e(t('an.tls.issuer'))}: ${e(c.issuer)} · ${e(c.keyAlgorithm)} ${c.keySize} · ${e(t('an.tls.daysLeft', { days: c.daysLeft }))}</span>` : e(t('an.tls.noCert'));
    return `<tr><td>${connLink(x.connection, x.host || x.remote)}</td><td>${e(x.version ?? '-')}</td><td class="mono small">${e(x.cipher ?? '-')}</td><td>${cert}</td>
      <td>${x.findings.map((f) => badge(f.severity, t(`an.tls.finding.${f.key}`))).join(' ')}</td></tr>`;
  }).join('');
  return `${intro('an.tls.intro')}<div class="an-columns">${counts(t('an.tls.versions'), r.versions)}${counts(t('an.tls.ciphers'), r.ciphers)}</div>
    <table class="an-table"><thead><tr><th>${e(t('an.tls.server'))}</th><th>${e(t('an.tls.version'))}</th><th>${e(t('an.tls.cipher'))}</th><th>${e(t('an.tls.cert'))}</th><th>${e(t('an.tls.findings'))}</th></tr></thead><tbody>${rows}</tbody></table>`;
}

export function dnsReportHtml(r: A.DnsReportResult): string {
  if (r.queries === 0 && r.encrypted.length === 0) return empty();
  const summary = t('an.dnsr.summary', { queries: r.queries, answered: r.answered, failures: r.failures, unanswered: r.unanswered, median: ms(r.medianMs), p90: ms(r.p90Ms) });
  const problems = r.problems.map((n) => `<tr><td>${e(n.name)}</td><td class="num">${n.queries}</td><td class="num">${n.failures}</td><td class="num">${n.unanswered}</td><td class="num">${ms(n.averageMs)}</td></tr>`).join('');
  const slow = r.slowest.map((d) => `<tr><td>${e(d.name)}</td><td>${e(d.type)}</td><td class="num">${ms(d.responseMs)}</td><td><button type="button" class="link" data-packet="${d.queryPacket}">#${d.queryPacket}</button></td></tr>`).join('');
  const enc = r.encrypted.map((x) => `<li>${e(x.kind)}: ${e(x.host)} (${e(formatBytes(x.bytes))})</li>`).join('');
  return `${intro('an.dnsr.intro')}<p>${e(summary)}</p>
    ${problems ? `<h4>${e(t('an.dnsr.problems'))}</h4><table class="an-table"><thead><tr><th>${e(t('an.dnsr.name'))}</th><th class="num">${e(t('an.dnsr.queries'))}</th><th class="num">${e(t('an.dnsr.failures'))}</th><th class="num">${e(t('an.dnsr.unanswered'))}</th><th class="num">${e(t('an.dnsr.avg'))}</th></tr></thead><tbody>${problems}</tbody></table>` : ''}
    ${slow ? `<h4>${e(t('an.dnsr.slowest'))}</h4><table class="an-table"><thead><tr><th>${e(t('an.dnsr.name'))}</th><th>${e(t('an.dnsr.type'))}</th><th class="num">${e(t('an.dnsr.time'))}</th><th></th></tr></thead><tbody>${slow}</tbody></table>` : ''}
    ${enc ? `<h4>${e(t('an.dnsr.encrypted'))}</h4><ul>${enc}</ul>` : ''}`;
}

const IO_COLORS = ['var(--c-ack)', 'var(--c-retrans)', 'var(--c-dns)', 'var(--c-tls)'];

export function ioGraphHtml(g: IoGraph, filters: readonly string[], unit: 'packets' | 'bytes'): string {
  const inputs = filters.map((f, i) => `<label class="io-filter"><span style="color:${IO_COLORS[i]}">&#9632;</span>
    <input type="text" data-io-filter="${i}" value="${e(f)}" placeholder="${e(t('an.io.placeholder'))}" aria-label="${e(t('an.io.filterN', { n: i + 1 }))}"></label>`).join('');
  const controls = `<div class="io-controls">${inputs}
    ${filters.length < IO_MAX_SERIES ? `<button type="button" class="ghost" data-io-add>${e(t('an.io.add'))}</button>` : ''}
    <select data-io-unit aria-label="${e(t('an.io.unit'))}"><option value="packets"${unit === 'packets' ? ' selected' : ''}>${e(t('an.io.packets'))}</option><option value="bytes"${unit === 'bytes' ? ' selected' : ''}>${e(t('an.io.bytes'))}</option></select></div>`;
  const errors = g.series.filter((s) => s.error).map((s) => `<p class="warn-note">${e(s.filter)}: ${e(s.error ?? '')}</p>`).join('');
  const data = g.series.map((s) => (unit === 'packets' ? s.packets : s.bytes));
  const n = Math.max(0, ...data.map((d) => d.length));
  if (n === 0) return `${intro('an.io.intro')}${controls}${empty()}`;
  const top = Math.max(1, ...data.flat());
  const W = 600, H = 160, step = W / n;
  const lines = data.map((d, si) => d.length === 0 ? '' :
    `<polyline fill="none" stroke="${IO_COLORS[si]}" stroke-width="2" points="${d.map((v, i) => `${(i * step + step / 2).toFixed(1)},${(H - (v / top) * (H - 6) - 2).toFixed(1)}`).join(' ')}"/>`).join('');
  const label = unit === 'bytes' ? formatBytes(top) : formatNumber(top);
  return `${intro('an.io.intro')}${controls}${errors}
    <svg class="an-io" viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" role="img" aria-label="${e(t('an.sections.iograph'))}" style="width:100%;height:200px">${lines}</svg>
    <p class="an-meta">${e(t('an.io.scale', { max: label, bucket: (g.bucketMs / 1000).toFixed(g.bucketMs < 100 ? 3 : 1) }))}</p>`;
}
