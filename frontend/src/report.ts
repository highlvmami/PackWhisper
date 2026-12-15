// M4 — printable capture report. The page is built in a hidden frame and sent to the print
// dialog; "Save as PDF" there produces the file, so no PDF library is bundled.
import { api } from './api';
import { escapeHtml, formatBytes, formatDuration, formatNumber } from './format';
import { language, t } from './i18n';
import type * as A from './analysisTypes';
import { changeLabel } from './analysisFormat';

export interface ReportData {
  label: string;
  generated: Date;
  summary: A.CaptureSummary;
  quality: A.QualityResult | null;
  findings: A.Finding[];
  plaintext: A.PlaintextWarning[];
  hierarchy: A.HierarchyNode[];
  conversations: A.ConversationRow[];
  talk: A.AppTalk[];
  expert: A.ExpertCount[];
  /** Two captures side by side (for example VPN off and on). Null when none were chosen. */
  comparison?: A.Comparison | null;
}

export async function collectReport(label: string, pair?: { a: A.CaptureSummary; b: A.CaptureSummary } | null): Promise<ReportData> {
  const [summary, quality, findings, plaintext, hierarchy, conversations, talk, expert] = await Promise.all([
    api.summary(label),
    api.quality(null).catch(() => null),
    api.findings().then((r) => r.findings).catch(() => []),
    api.plaintext().catch(() => []),
    api.stats<A.HierarchyNode[]>('hierarchy').catch(() => []),
    api.stats<A.ConversationRow[]>('conversations').catch(() => []),
    api.talk().catch(() => []),
    api.expert().then((r) => r.counts).catch(() => []),
  ]);
  const comparison = pair ? await api.compare(pair.a, pair.b).catch(() => null) : null;
  return { label, generated: new Date(), summary, quality, findings, plaintext, hierarchy, conversations, talk, expert, comparison };
}

function table(head: string[], rows: string[][]): string {
  if (rows.length === 0) return `<p class="none">${escapeHtml(t('report.none'))}</p>`;
  return `<table><thead><tr>${head.map((h) => `<th>${escapeHtml(h)}</th>`).join('')}</tr></thead><tbody>${rows.map((r) => `<tr>${r.map((c) => `<td>${escapeHtml(c)}</td>`).join('')}</tr>`).join('')}</tbody></table>`;
}

export function flattenHierarchy(nodes: readonly A.HierarchyNode[], depth = 0): { name: string; packets: number; bytes: number }[] {
  return nodes.flatMap((n) => [{ name: `${'  '.repeat(depth)}${n.protocol}`, packets: n.packets, bytes: n.bytes }, ...flattenHierarchy(n.children, depth + 1)]);
}

/** Pure: the "two captures side by side" section of the report. */
export function comparisonHtml(c: A.Comparison): string {
  const dash = (v: number | null, unit: string) => (v === null ? '-' : `${formatNumber(v, 1)} ${unit}`);
  const head = [t('report.compare.what'), `A: ${c.a.label || t('an.compare.unnamed')}`, `B: ${c.b.label || t('an.compare.unnamed')}`];
  const metrics: string[][] = [
    [t('an.compare.duration'), formatDuration(c.a.durationSeconds), formatDuration(c.b.durationSeconds)],
    [t('an.compare.packets'), formatNumber(c.a.packets), formatNumber(c.b.packets)],
    [t('an.compare.connections'), formatNumber(c.a.connections), formatNumber(c.b.connections)],
    [t('an.compare.bytes'), formatBytes(c.a.bytes), formatBytes(c.b.bytes)],
    [t('an.compare.rtt'), dash(c.a.avgRttMs, 'ms'), dash(c.b.avgRttMs, 'ms')],
    [t('an.compare.retrans'), dash(c.a.retransmissionPercent, '%'), dash(c.b.retransmissionPercent, '%')],
    [t('an.compare.quality'), c.a.quality === null ? '-' : String(c.a.quality), c.b.quality === null ? '-' : String(c.b.quality)],
  ];
  const changes = (title: string, rows: A.CompareRow[], fmt: (n: number) => string): string => {
    const shown = rows.filter((r) => r.change !== 'same').slice(0, 10);
    return shown.length === 0 ? '' : `<h3>${escapeHtml(title)}</h3>${table([t('report.col.name'), 'A', 'B', t('report.compare.change')],
      shown.map((r) => [r.key || t('an.unknownApp'), fmt(r.a), fmt(r.b), `${changeLabel(r.a, r.b)} (${t(`an.compare.${r.change}`)})`]))}`;
  };
  return `<p class="note">${escapeHtml(t('report.compare.note'))}</p>${table(head, metrics)}
    ${changes(t('an.compare.apps'), c.apps, formatBytes)}${changes(t('an.compare.domains'), c.domains, formatBytes)}${changes(t('an.compare.protocols'), c.protocols, (n) => formatNumber(n))}`;
}

/** Pure: turns collected data into a complete HTML document (A4, print stylesheet). */
export function buildReportHtml(d: ReportData): string {
  const s = d.summary;
  const facts: [string, string][] = [
    [t('report.facts.source'), d.label],
    [t('report.facts.created'), d.generated.toLocaleString(language() === 'en' ? 'en-GB' : 'tr-TR')],
    [t('report.facts.duration'), formatDuration(s.durationSeconds)],
    [t('report.facts.packets'), formatNumber(s.packets)],
    [t('report.facts.connections'), formatNumber(s.connections)],
    [t('report.facts.bytes'), formatBytes(s.bytes)],
    [t('report.facts.rtt'), s.avgRttMs === null ? '-' : `${formatNumber(s.avgRttMs, 1)} ms`],
    [t('report.facts.retrans'), s.retransmissionPercent === null ? '-' : `${formatNumber(s.retransmissionPercent, 1)} %`],
    [t('report.facts.quality'), d.quality?.score == null ? '-' : `${Math.round(d.quality.score)} / 100`],
  ];
  const proto = flattenHierarchy(d.hierarchy).slice(0, 25);
  const conv = [...d.conversations].sort((a, b) => b.bytesAtoB + b.bytesBtoA - a.bytesAtoB - a.bytesBtoA).slice(0, 15);
  const apps = [...d.talk].sort((a, b) => b.bytesSent + b.bytesReceived - a.bytesSent - a.bytesReceived).slice(0, 15);
  const domains = Object.entries(s.domains).sort((a, b) => b[1] - a[1]).slice(0, 15);
  const countries = Object.entries(s.countries).sort((a, b) => b[1] - a[1]).slice(0, 10);

  const body = `
    <h1>${escapeHtml(t('report.title'))}</h1>
    <p class="sub">${escapeHtml(d.label)}</p>
    <h2>${escapeHtml(t('report.sections.summary'))}</h2>
    <dl>${facts.map(([k, v]) => `<dt>${escapeHtml(k)}</dt><dd>${escapeHtml(v)}</dd>`).join('')}</dl>
    ${d.comparison ? `<h2>${escapeHtml(t('report.sections.comparison'))}</h2>${comparisonHtml(d.comparison)}` : ''}
    <h2>${escapeHtml(t('report.sections.protocols'))}</h2>
    ${table([t('report.col.protocol'), t('report.col.packets'), t('report.col.bytes')], proto.map((p) => [p.name, formatNumber(p.packets), formatBytes(p.bytes)]))}
    <h2>${escapeHtml(t('report.sections.apps'))}</h2>
    ${table([t('report.col.app'), t('report.col.connections'), t('report.col.sent'), t('report.col.received')], apps.map((a) => [a.app, formatNumber(a.connections), formatBytes(a.bytesSent), formatBytes(a.bytesReceived)]))}
    <h2>${escapeHtml(t('report.sections.conversations'))}</h2>
    ${table([t('report.col.between'), t('report.col.transport'), t('report.col.packets'), t('report.col.bytes')], conv.map((c) => [`${c.a} - ${c.b}`, c.transport.toUpperCase(), formatNumber(c.packets), formatBytes(c.bytesAtoB + c.bytesBtoA)]))}
    <h2>${escapeHtml(t('report.sections.names'))}</h2>
    ${table([t('report.col.name'), t('report.col.count')], domains.map(([k, v]) => [k, formatNumber(v)]))}
    <h2>${escapeHtml(t('report.sections.countries'))}</h2>
    ${table([t('report.col.country'), t('report.col.count')], countries.map(([k, v]) => [k, formatNumber(v)]))}
    <h2>${escapeHtml(t('report.sections.findings'))}</h2>
    <p class="note">${escapeHtml(t('report.findingsNote'))}</p>
    ${table([t('report.col.level'), t('report.col.finding')], d.findings.slice(0, 40).map((f) => [t(`an.alerts.level.${f.level}`), t(f.key, f.args)]))}
    <h2>${escapeHtml(t('report.sections.plaintext'))}</h2>
    ${table([t('report.col.protocol'), t('report.col.host'), t('report.col.request')], d.plaintext.slice(0, 40).map((p) => [p.kind.toUpperCase(), p.host, [p.method, p.target].filter(Boolean).join(' ')]))}
    <h2>${escapeHtml(t('report.sections.expert'))}</h2>
    ${table([t('report.col.level'), t('report.col.group'), t('report.col.count')], d.expert.slice(0, 40).map((e) => [e.severity, e.group, formatNumber(e.count)]))}
    <p class="foot">${escapeHtml(t('report.footer'))}</p>`;

  return `<!doctype html><html lang="${language()}"><head><meta charset="utf-8"><title>${escapeHtml(t('report.title'))} - ${escapeHtml(d.label)}</title><style>
    @page { size: A4; margin: 16mm; }
    body { font: 11pt/1.45 "Segoe UI", system-ui, sans-serif; color: #111; }
    h1 { font-size: 22pt; margin: 0 0 2pt; } .sub { color: #555; margin: 0 0 14pt; }
    h3 { font-size: 11pt; margin: 10pt 0 4pt; break-after: avoid; }
    h2 { font-size: 13pt; margin: 16pt 0 6pt; border-bottom: 1px solid #bbb; padding-bottom: 2pt; break-after: avoid; }
    dl { display: grid; grid-template-columns: 38% 1fr; gap: 2pt 10pt; margin: 0; } dt { color: #555; } dd { margin: 0; }
    table { width: 100%; border-collapse: collapse; font-size: 9.5pt; break-inside: auto; } tr { break-inside: avoid; }
    th, td { text-align: left; padding: 2pt 6pt; border-bottom: 1px solid #ddd; vertical-align: top; } th { background: #f1f1f1; }
    .none, .note, .foot { color: #666; font-size: 9.5pt; } .foot { margin-top: 18pt; border-top: 1px solid #bbb; padding-top: 6pt; }
  </style></head><body>${body}</body></html>`;
}

/** Opens the print dialog with the report; the user picks "Save as PDF". */
export async function printReport(label: string, pair?: { a: A.CaptureSummary; b: A.CaptureSummary } | null): Promise<void> {
  const html = buildReportHtml(await collectReport(label, pair));
  const frame = document.createElement('iframe');
  frame.setAttribute('aria-hidden', 'true');
  frame.style.cssText = 'position:fixed;width:0;height:0;border:0;right:0;bottom:0;';
  document.body.appendChild(frame);
  const doc = frame.contentDocument!;
  doc.open();
  doc.write(html);
  doc.close();
  await new Promise((r) => setTimeout(r, 50));
  frame.contentWindow!.focus();
  frame.contentWindow!.addEventListener('afterprint', () => frame.remove());
  frame.contentWindow!.print();
}
