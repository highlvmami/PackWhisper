// F1-F5, N1-N4, P7, P8 — the "Analyses" tab. One sub-page per analysis; data comes from /api/analysis/*.
// Findings use the tone of an information panel, never an alarm (F3): every one has a harmless explanation.
import { api } from '../api';
import { escapeHtml, formatBytes, formatDuration, formatNumber } from '../format';
import { language as getLanguage, t } from '../i18n';
import { changeLabel, parseSummary, phaseSpan, qualityClass, rangeStart } from '../analysisFormat';
import type * as A from '../analysisTypes';
import { countryName } from './mapView';
import { saveBlob } from '../exportImage';
import { average, sparkline, type HealthRecord } from '../healthHistory';
import { privacyHtml } from './analysisPrivacy';
import { buildIoGraph } from '../ioGraph';
import { dnsReportHtml, ioGraphHtml, latencyHtml, storyHtml, tcpHtml, timelineHtml, tlsHtml } from './analysisStage16';
import { sortRows, toCsv, toJson, type Row } from '../tableExport';

export type Section = 'health' | 'overview' | 'apps' | 'alerts' | 'dns' | 'site' | 'quality' | 'trackers' | 'compare' | 'expert' | 'files' | 'voip' | 'stats' | 'story' | 'timeline' | 'latency' | 'tcp' | 'tls' | 'dnsreport' | 'iograph' | 'privacy';
export type StatsKind = 'hierarchy' | 'conversations' | 'endpoints' | 'lengths' | 'dns' | 'http';

export const SECTIONS: readonly Section[] = ['story', 'health', 'overview', 'apps', 'alerts', 'dns', 'site', 'quality', 'trackers', 'compare', 'expert', 'files', 'voip', 'stats', 'timeline', 'latency', 'tcp', 'tls', 'dnsreport', 'iograph', 'privacy'];
export const STATS_KINDS: readonly StatsKind[] = ['hierarchy', 'conversations', 'endpoints', 'lengths', 'dns', 'http'];

export interface AnalysisDeps {
  selectedConnection(): string | null;
  packetRows(): readonly import('../types').PacketRow[];
  gotoPacket(n: number): void;
  gotoConnection(key: string): void;
  applyFilter(text: string): void;
  showChartsApps(): void;
  message(text: string, kind?: 'info' | 'error'): void;
}

const PHASE_COLORS: Record<string, string> = { dns: 'var(--c-dns)', tcp: 'var(--c-handshake)', tls: 'var(--c-tls)', ttfb: 'var(--c-retrans)', transfer: 'var(--c-ack)' };

export class AnalysisView {
  private section: Section = 'story';
  private statsKind: StatsKind = 'hierarchy';
  private statsSort: { key: string; desc: boolean } | null = null;
  private statsRows: Row[] = [];
  private visible = false;
  private seq = 0;
  private readonly nav: HTMLElement;
  private readonly body: HTMLElement;
  // Remembered between visits to the pages.
  private thresholds: Partial<A.Thresholds> = {};
  private appRange = 0;
  private dnsSearch = '';
  private dnsApp = '';
  private site = '';
  private qualityScope: 'all' | 'connection' = 'all';
  private expertSeverity = '';
  private summaries: { a: A.CaptureSummary | null; b: A.CaptureSummary | null } = { a: null, b: null };

  /** The two captures chosen on the Compare page; the report adds a comparison section when both are set. */
  get comparisonSlots(): { a: A.CaptureSummary; b: A.CaptureSummary } | null {
    return this.summaries.a && this.summaries.b ? { a: this.summaries.a, b: this.summaries.b } : null;
  }
  private expanded = new Set<string>();
  private ioFilters: string[] = ['', 'tcp.retransmission'];
  private ioUnit: 'packets' | 'bytes' = 'packets';

  constructor(host: HTMLElement, private readonly deps: AnalysisDeps) {
    host.classList.add('analysis-view');
    host.innerHTML = '<nav class="an-nav" role="tablist"></nav><div class="an-body"></div>';
    this.nav = host.querySelector('.an-nav')!;
    this.body = host.querySelector('.an-body')!;
    this.nav.addEventListener('click', (e) => {
      const target = e.target as HTMLElement;
      if (target.closest('[data-refresh]')) { void this.render(); return; }
      const b = target.closest<HTMLElement>('[data-section]');
      if (b) this.show(b.dataset.section as Section);
    });
    this.body.addEventListener('click', (e) => void this.onClick(e));
    this.body.addEventListener('change', (e) => this.onChange(e));
    this.body.addEventListener('input', (e) => this.onInput(e));
  }

  setVisible(visible: boolean): void {
    this.visible = visible;
    if (visible) void this.render();
  }

  show(section: Section, stats?: StatsKind): void {
    this.section = section;
    if (stats) this.statsKind = stats;
    void this.render();
  }

  current(): Section { return this.section; }

  /** Re-reads the data of the open page (new session, more packets). */
  refresh(): void {
    if (this.visible) void this.render();
  }

  retranslate(): void {
    if (this.visible) void this.render();
  }

  private renderNav(): void {
    this.nav.innerHTML = SECTIONS.map((s) =>
      `<button type="button" role="tab" class="an-tab ${s === this.section ? 'active' : ''}" aria-selected="${s === this.section}" data-section="${s}">${escapeHtml(t(`an.sections.${s}`))}</button>`).join('')
      + `<button type="button" class="an-refresh ghost" data-refresh title="${escapeHtml(t('an.refresh'))}">${escapeHtml(t('an.refresh'))}</button>`;
  }

  private async render(): Promise<void> {
    this.renderNav();
    const ticket = ++this.seq;
    const html = await this.build().catch(() => `<div class="empty">${escapeHtml(t('errors.generic'))}</div>`);
    if (ticket !== this.seq) return; // a newer render replaced this one
    this.body.innerHTML = html;
  }

  private async build(): Promise<string> {
    switch (this.section) {
      case 'iograph': return ioGraphHtml(buildIoGraph(this.deps.packetRows(), this.ioFilters), this.ioFilters, this.ioUnit);
      case 'privacy': { const [now, past] = await Promise.all([api.plaintext(), api.privacyHistory()]); return privacyHtml(now, past); }
      case 'story': return storyHtml(await api.story());
      case 'timeline': return timelineHtml(await api.timeline());
      case 'latency': return latencyHtml(await api.latency());
      case 'tcp': return tcpHtml(await api.tcpDiagnosis());
      case 'tls': return tlsHtml(await api.tlsReport());
      case 'dnsreport': return dnsReportHtml(await api.dnsReport());
      case 'health': return this.health(await api.healthHistory());
      case 'overview': return this.overview(await api.talk());
      case 'apps': return this.apps(await api.appUsage(await this.rangeFrom()));
      case 'alerts': return this.alerts(await api.findings(this.thresholds), await api.plaintext());
      case 'dns': return this.dns(await api.dnsHistory(this.dnsSearch, this.dnsApp), await api.talk());
      case 'site': return this.siteBody();
      case 'quality': return this.quality(await api.quality(this.qualityScope === 'connection' ? this.deps.selectedConnection() : null));
      case 'trackers': return this.trackers(await api.trackers());
      case 'compare': return this.compare();
      case 'expert': return this.expert(await api.expert(this.expertSeverity || undefined));
      case 'files': return this.files(await api.files());
      case 'voip': return this.voip(await api.voip());
      case 'stats': return this.stats();
    }
  }

  private voip(list: A.RtpStream[]): string {
    const rows = list.map((r) => `<tr>
      <td>${escapeHtml(r.source)}:${r.sourcePort} → ${escapeHtml(r.destination)}:${r.destinationPort}</td><td>${escapeHtml(r.codec)}</td>
      <td class="num">${formatNumber(r.packets)}</td><td class="num">${r.lost} (${r.lostPercent.toFixed(1)} %)</td>
      <td class="num">${r.jitterMs.toFixed(1)} ms</td><td class="num">${formatDuration(r.durationSeconds)}</td>
      <td><button type="button" class="ghost" data-packet="${r.firstPacket}">${escapeHtml(t('an.voip.first'))}</button>
      ${r.canExportAudio ? `<a class="button ghost" href="/api/analysis/voip/audio?id=${encodeURIComponent(r.id)}" download="call.wav">${escapeHtml(t('an.voip.audio'))}</a>` : ''}</td></tr>`).join('');
    return AnalysisView.intro('an.voip.intro')
      + (list.length === 0 ? `<div class="empty">${escapeHtml(t('an.voip.none'))}</div>`
        : `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.voip.stream'))}</th><th>${escapeHtml(t('an.voip.codec'))}</th><th class="num">${escapeHtml(t('an.stats.packets'))}</th><th class="num">${escapeHtml(t('an.voip.lost'))}</th><th class="num">${escapeHtml(t('an.voip.jitter'))}</th><th class="num">${escapeHtml(t('an.stats.duration'))}</th><th></th></tr></thead><tbody>${rows}</tbody></table>`);
  }

  private files(list: A.ExtractedFile[]): string {
    const rows = list.map((f) => `<tr>
      <td>${escapeHtml(f.name)}</td><td>${escapeHtml(f.contentType || '-')}</td><td class="num">${escapeHtml(formatBytes(f.size))}</td>
      <td>${escapeHtml(f.host)}</td><td class="mono small" title="${escapeHtml(f.sha256)}">${escapeHtml(f.sha256.slice(0, 12))}…</td>
      <td>${f.complete ? '' : `<span class="badge warn">${escapeHtml(t('an.files.partial'))}</span> `}<a class="button ghost" href="/api/analysis/files/download?connection=${encodeURIComponent(f.connection)}&index=${f.index}" download="${escapeHtml(f.name)}">${escapeHtml(t('an.files.save'))}</a>
      <button type="button" class="ghost" data-connection="${escapeHtml(f.connection)}">${escapeHtml(t('an.files.show'))}</button></td></tr>`).join('');
    return AnalysisView.intro('an.files.intro')
      + `<p class="warn-note">${escapeHtml(t('an.files.warning'))}</p>`
      + (list.length === 0 ? `<div class="empty">${escapeHtml(t('an.files.none'))}</div>`
        : `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.files.name'))}</th><th>${escapeHtml(t('an.files.type'))}</th><th class="num">${escapeHtml(t('an.files.size'))}</th><th>${escapeHtml(t('an.files.host'))}</th><th>SHA-256</th><th></th></tr></thead><tbody>${rows}</tbody></table>`);
  }

  // ---------- helpers ----------

  private health(records: HealthRecord[]): string {
    if (records.length === 0) return AnalysisView.intro('an.health.intro') + `<div class="empty">${escapeHtml(t('an.health.none'))}</div>`;
    const rtt = records.map((r) => r.avgRttMs), loss = records.map((r) => r.retransmissionPercent), quality = records.map((r) => r.quality);
    const fmt = (v: number | null, digits = 1, unit = '') => (v === null ? '-' : `${formatNumber(v, digits)}${unit}`);
    const chart = (title: string, values: (number | null)[], unit: string, digits: number) => `<div class="an-card health-card"><header><strong>${escapeHtml(title)}</strong>
      <span class="muted">${escapeHtml(t('an.health.average'))}: ${fmt(average(values), digits, unit)}</span></header>${sparkline(values)}</div>`;
    const locale = getLanguage() === 'tr' ? 'tr-TR' : 'en-GB';
    return AnalysisView.intro('an.health.intro')
      + `<div class="an-two">${chart(t('an.health.rtt'), rtt, ' ms', 1)}${chart(t('an.health.loss'), loss, ' %', 2)}${chart(t('an.health.quality'), quality, '', 0)}</div>`
      + `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.health.when'))}</th><th class="num">${escapeHtml(t('an.stats.duration'))}</th><th class="num">${escapeHtml(t('an.stats.packets'))}</th><th class="num">${escapeHtml(t('an.health.rtt'))}</th><th class="num">${escapeHtml(t('an.health.loss'))}</th><th class="num">${escapeHtml(t('an.health.quality'))}</th></tr></thead><tbody>${[...records].reverse().map((r) =>
        `<tr><td>${escapeHtml(new Date(r.at).toLocaleString(locale))}</td><td class="num">${formatDuration(r.durationSeconds)}</td><td class="num">${formatNumber(r.packets)}</td><td class="num">${fmt(r.avgRttMs, 1, ' ms')}</td><td class="num">${fmt(r.retransmissionPercent, 2, ' %')}</td><td class="num">${fmt(r.quality, 0)}</td></tr>`).join('')}</tbody></table>`
      + `<p><button type="button" class="ghost" data-health-clear>${escapeHtml(t('an.health.clear'))}</button> <span class="muted">${escapeHtml(t('an.health.privacy'))}</span></p>`;
  }

  private static intro(key: string): string {
    return `<p class="an-intro">${escapeHtml(t(key))}</p>`;
  }

  private static appName(app: string): string {
    return app || t('an.unknownApp');
  }

  private static empty(): string {
    return `<div class="empty">${escapeHtml(t('an.noData'))}</div>`;
  }

  private static bar(value: number, max: number, cls = ''): string {
    const w = max > 0 ? Math.max(1, Math.round((value / max) * 100)) : 0;
    return `<span class="an-bar ${cls}"><i style="width:${w}%"></i></span>`;
  }

  private static country(code: string | null): string {
    return code ? `<span class="an-cc" title="${escapeHtml(countryName(code, getLanguage()))}">${escapeHtml(code)}</span>` : '';
  }

  private static time(ms: number): string {
    return new Date(ms).toLocaleTimeString(getLanguage() === 'tr' ? 'tr-TR' : 'en-GB');
  }

  private static packetLink(n: number): string {
    return n > 0 ? `<button type="button" class="link" data-packet="${n}">#${n}</button>` : '';
  }

  // ---------- F1 ----------

  private overview(rows: A.AppTalk[]): string {
    if (rows.length === 0) return AnalysisView.empty();
    const max = Math.max(...rows.map((r) => r.bytesSent + r.bytesReceived), 1);
    const cards = rows.map((r) => {
      const open = this.expanded.has(`talk:${r.app}`);
      const remotes = (open ? r.remotes : r.remotes.slice(0, 6)).map((x) =>
        `<tr><td>${escapeHtml(x.host)}</td><td>${AnalysisView.country(x.country)}</td><td class="num">${x.connections}</td><td class="num">${formatBytes(x.bytesSent)}</td><td class="num">${formatBytes(x.bytesReceived)}</td></tr>`).join('');
      const more = r.remotes.length > 6 ? `<button type="button" class="link" data-toggle="talk:${escapeHtml(r.app)}">${escapeHtml(open ? t('an.less') : t('an.more', { count: r.remotes.length - 6 }))}</button>` : '';
      const countries = r.countries.map((c) => countryName(c, getLanguage())).join(', ');
      return `<section class="an-card">
        <header><strong>${escapeHtml(AnalysisView.appName(r.app))}</strong>
          <span class="muted">${escapeHtml(t('an.talk.summary', { connections: r.connections, sent: formatBytes(r.bytesSent), received: formatBytes(r.bytesReceived) }))}</span></header>
        ${AnalysisView.bar(r.bytesSent + r.bytesReceived, max)}
        ${countries ? `<p class="muted">${escapeHtml(t('an.talk.countries'))}: ${escapeHtml(countries)}</p>` : ''}
        <table class="an-table"><thead><tr><th>${escapeHtml(t('an.talk.host'))}</th><th></th><th class="num">${escapeHtml(t('an.talk.connections'))}</th><th class="num">${escapeHtml(t('an.sent'))}</th><th class="num">${escapeHtml(t('an.received'))}</th></tr></thead><tbody>${remotes}</tbody></table>${more}
      </section>`;
    }).join('');
    return AnalysisView.intro('an.talk.intro') + cards;
  }

  // ---------- F2 / N5 ----------

  private async rangeFrom(): Promise<number | undefined> {
    if (this.appRange === 0) return undefined;
    const all = await api.appUsage();
    const end = Math.max(0, ...all.map((a) => a.lastSeen));
    return rangeStart(end, this.appRange);
  }

  private apps(rows: A.AppUsage[]): string {
    const ranges = [0, 1, 5, 15, 60];
    const select = `<label>${escapeHtml(t('an.apps.range'))} <select data-range>${ranges.map((m) =>
      `<option value="${m}" ${m === this.appRange ? 'selected' : ''}>${escapeHtml(m === 0 ? t('an.apps.all') : t('an.apps.lastMinutes', { minutes: m }))}</option>`).join('')}</select></label>
      <button type="button" class="ghost" data-timeline>${escapeHtml(t('an.apps.timeline'))}</button>`;
    if (rows.length === 0) return AnalysisView.intro('an.apps.intro') + `<div class="an-tools">${select}</div>` + AnalysisView.empty();
    const max = Math.max(...rows.map((r) => r.bytesSent + r.bytesReceived), 1);
    const body = rows.map((r) => `<tr><td>${escapeHtml(AnalysisView.appName(r.app))}</td>
      <td class="wide">${AnalysisView.bar(r.bytesSent + r.bytesReceived, max)}</td>
      <td class="num">${formatBytes(r.bytesSent)}</td><td class="num">${formatBytes(r.bytesReceived)}</td><td class="num">${formatBytes(r.bytesSent + r.bytesReceived)}</td><td class="num">${r.connections}</td></tr>`).join('');
    return AnalysisView.intro('an.apps.intro') + `<div class="an-tools">${select}</div>
      <table class="an-table"><thead><tr><th>${escapeHtml(t('an.app'))}</th><th></th><th class="num">${escapeHtml(t('an.sent'))}</th><th class="num">${escapeHtml(t('an.received'))}</th><th class="num">${escapeHtml(t('an.total'))}</th><th class="num">${escapeHtml(t('an.talk.connections'))}</th></tr></thead><tbody>${body}</tbody></table>`;
  }

  // ---------- F3 / N4 ----------

  private alerts(result: A.FindingsResult, plain: A.PlaintextWarning[]): string {
    const th = result.thresholds;
    const field = (id: keyof A.Thresholds, value: number, step = 1) =>
      `<label>${escapeHtml(t(`an.alerts.th.${id}`))} <input type="number" data-th="${id}" value="${value}" step="${step}" min="0" /></label>`;
    const settings = `<details class="an-details"><summary>${escapeHtml(t('an.alerts.thresholds'))}</summary><div class="an-tools">
      ${field('portScanPorts', th.portScanPorts)}${field('portScanWindowSeconds', th.portScanWindowSeconds)}${field('failedConnections', th.failedConnections)}${field('longNameLength', th.longNameLength)}${field('randomNameEntropy', th.randomNameEntropy, 0.1)}
      <button type="button" class="ghost" data-th-reset>${escapeHtml(t('an.alerts.reset'))}</button></div></details>`;
    const list = result.findings.length === 0
      ? `<div class="an-ok">${escapeHtml(t('an.alerts.none'))}</div>`
      : result.findings.map((f) => `<article class="an-finding lvl-${f.level}">
          <span class="an-level">${escapeHtml(t(`an.alerts.level.${f.level}`))}</span>
          <div><p>${escapeHtml(t(f.key, f.args))}</p>
          <p class="muted">${escapeHtml(t(`${f.key}Benign`, f.args))}</p>
          <p class="an-meta">${AnalysisView.time(f.time)} ${f.connection ? `<button type="button" class="link" data-connection="${escapeHtml(f.connection)}">${escapeHtml(t('an.goConnection'))}</button>` : ''} ${f.packets[0] ? AnalysisView.packetLink(f.packets[0]) : ''}</p></div></article>`).join('');

    const plainHtml = plain.length === 0
      ? `<div class="an-ok">${escapeHtml(t('an.plain.none'))}</div>`
      : `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.plain.protocol'))}</th><th>${escapeHtml(t('an.talk.host'))}</th><th>${escapeHtml(t('an.plain.request'))}</th><th>${escapeHtml(t('an.app'))}</th><th></th></tr></thead><tbody>${plain.map((w) =>
        `<tr class="${w.isForm ? 'an-hot' : ''}"><td>${escapeHtml(w.kind.toUpperCase())}${w.isForm ? ` <span class="an-tag">${escapeHtml(t('an.plain.form'))}</span>` : ''}${w.hasCredentialsHeader ? ` <span class="an-tag">${escapeHtml(t('an.plain.credentials'))}</span>` : ''}</td>
        <td>${escapeHtml(w.host)}</td><td>${escapeHtml([w.method, w.target].filter(Boolean).join(' '))}</td><td>${escapeHtml(AnalysisView.appName(w.app))}</td>
        <td>${w.connection ? `<button type="button" class="link" data-connection="${escapeHtml(w.connection)}">${escapeHtml(t('an.goConnection'))}</button>` : ''}</td></tr>`).join('')}</tbody></table>`;

    return AnalysisView.intro('an.alerts.intro') + settings + `<h3>${escapeHtml(t('an.alerts.title'))}</h3>${list}
      <h3>${escapeHtml(t('an.plain.title'))}</h3><p class="muted">${escapeHtml(t('an.plain.intro'))}</p>${plainHtml}`;
  }

  // ---------- F4 ----------

  private dns(rows: A.DnsHistoryEntry[], talk: A.AppTalk[]): string {
    const apps = talk.map((a) => a.app).filter(Boolean);
    const tools = `<div class="an-tools"><input type="search" data-dns-search value="${escapeHtml(this.dnsSearch)}" placeholder="${escapeHtml(t('an.dns.search'))}" />
      <select data-dns-app><option value="">${escapeHtml(t('an.dns.allApps'))}</option>${apps.map((a) => `<option ${a === this.dnsApp ? 'selected' : ''}>${escapeHtml(a)}</option>`).join('')}</select>
      <span class="muted">${escapeHtml(t('an.dns.count', { count: rows.length }))}</span></div>`;
    if (rows.length === 0) return AnalysisView.intro('an.dns.intro') + tools + AnalysisView.empty();
    const body = rows.slice(0, 1000).map((r) => {
      const code = r.responseCode === null ? `<span class="an-tag warn">${escapeHtml(t('an.dns.noAnswer'))}</span>` : r.responseCode === 'NOERROR' ? '' : `<span class="an-tag warn">${escapeHtml(r.responseCode)}</span>`;
      return `<tr><td>${AnalysisView.time(r.time)}</td><td>${escapeHtml(r.name)}</td><td>${escapeHtml(r.type)}</td><td>${code}</td>
        <td class="num">${r.responseMs === null ? '' : `${r.responseMs.toFixed(1)} ms`}</td><td>${escapeHtml(r.answers.slice(0, 4).join(', '))}${r.answers.length > 4 ? '…' : ''}</td>
        <td>${escapeHtml(AnalysisView.appName(r.app))}</td><td>${AnalysisView.packetLink(r.queryPacket)}</td></tr>`;
    }).join('');
    return AnalysisView.intro('an.dns.intro') + tools + `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.time'))}</th><th>${escapeHtml(t('an.dns.name'))}</th><th>${escapeHtml(t('an.dns.type'))}</th><th></th><th class="num">${escapeHtml(t('an.dns.time'))}</th><th>${escapeHtml(t('an.dns.answers'))}</th><th>${escapeHtml(t('an.app'))}</th><th></th></tr></thead><tbody>${body}</tbody></table>`;
  }

  // ---------- F5 ----------

  private async siteBody(): Promise<string> {
    const sites = await api.sites();
    if (sites.length === 0) return AnalysisView.intro('an.site.intro') + AnalysisView.empty();
    if (!sites.includes(this.site)) this.site = sites[0];
    const select = `<div class="an-tools"><label>${escapeHtml(t('an.site.pick'))} <select data-site>${sites.slice(0, 200).map((s) => `<option ${s === this.site ? 'selected' : ''}>${escapeHtml(s)}</option>`).join('')}</select></label></div>`;
    const w = await api.waterfall(this.site);
    const legend = Object.keys(PHASE_COLORS).map((p) => `<span class="an-legend"><i style="background:${PHASE_COLORS[p]}"></i>${escapeHtml(t(`an.site.phase.${p}`))}</span>`).join('');
    const rows = w.rows.map((r) => `<div class="wf-row"><div class="wf-label" title="${escapeHtml(r.label)}">${escapeHtml(r.label)}</div><div class="wf-track">${r.phases.map((p) => {
      const s = phaseSpan(p, w.totalMs);
      const label = `${t(`an.site.phase.${p.id}`)}: ${p.durationMs.toFixed(p.durationMs < 10 ? 1 : 0)} ms${p.estimated ? ` (${t('an.estimated')})` : ''}`;
      return `<span class="wf-phase ${p.estimated ? 'est' : ''}" style="left:${s.left}%;width:${s.width}%;background:${PHASE_COLORS[p.id] ?? 'var(--accent)'}" title="${escapeHtml(label)}"></span>`;
    }).join('')}</div></div>`).join('');
    const comment = w.slowestPhase
      ? `<p class="an-comment">${escapeHtml(t('an.site.slowest', { phase: t(`an.site.phase.${w.slowestPhase}`), ms: Math.round(w.slowestMs) }))} ${escapeHtml(t(`an.site.comment.${w.slowestPhase}`))}</p>`
      : `<p class="muted">${escapeHtml(t('an.site.noPhases'))}</p>`;
    return AnalysisView.intro('an.site.intro') + select + `<div class="an-legendbar">${legend}</div><div class="wf">${rows}</div>
      <p class="muted">${escapeHtml(t('an.site.total', { ms: Math.round(w.totalMs) }))} · ${escapeHtml(t('an.site.estimatedNote'))}</p>${comment}`;
  }

  // ---------- N2 ----------

  private quality(q: A.QualityResult): string {
    const scope = `<div class="an-tools"><label><input type="radio" name="qscope" data-qscope="all" ${this.qualityScope === 'all' ? 'checked' : ''}/> ${escapeHtml(t('an.quality.all'))}</label>
      <label><input type="radio" name="qscope" data-qscope="connection" ${this.qualityScope === 'connection' ? 'checked' : ''}/> ${escapeHtml(t('an.quality.selected'))}</label></div>`;
    const score = q.score === null
      ? `<div class="q-score q-unknown"><strong>–</strong><span>${escapeHtml(t('an.quality.unknown'))}</span></div>`
      : `<div class="q-score ${qualityClass(q.score)}"><strong>${q.score}</strong><span>${escapeHtml(t(`an.quality.rating.${q.rating}`))}</span></div>`;
    const parts = q.parts.map((p) => `<tr><td>${escapeHtml(t(`an.quality.part.${p.id}`))}</td>
      <td class="num">${p.value === null ? '–' : `${formatNumber(p.value, 1)} ${escapeHtml(p.unit)}`}</td>
      <td class="wide">${AnalysisView.bar(p.pointsLost, p.maxPoints, 'warn')}</td><td class="num">−${p.pointsLost.toFixed(1)} / ${p.maxPoints}</td></tr>`).join('');
    return AnalysisView.intro('an.quality.intro') + scope + `<div class="q-wrap">${score}<div><table class="an-table"><thead><tr><th>${escapeHtml(t('an.quality.measure'))}</th><th class="num">${escapeHtml(t('an.quality.value'))}</th><th></th><th class="num">${escapeHtml(t('an.quality.points'))}</th></tr></thead><tbody>${parts}</tbody></table>
      <p class="muted">${escapeHtml(t('an.quality.basis', { samples: q.rttSamples, segments: q.dataSegments }))}</p><p class="muted">${escapeHtml(t('an.quality.model'))}</p></div></div>`;
  }

  // ---------- N3 ----------

  private trackers(result: A.TrackerResult): string {
    const info = `<p class="muted">${escapeHtml(t('an.trackers.list', { name: result.list.name || '–', count: result.list.count }))}</p>`;
    if (result.apps.length === 0) return AnalysisView.intro('an.trackers.intro') + info + `<div class="an-ok">${escapeHtml(t('an.trackers.none'))}</div>`;
    const cards = result.apps.map((a) => {
      const cats = Object.entries(a.categories).map(([c, n]) => `<span class="an-tag">${escapeHtml(t(`an.trackers.cat.${c}`))}: ${n}</span>`).join(' ');
      const hosts = a.hosts.slice(0, 15).map((h) => `<tr><td>${escapeHtml(h.host)}</td><td>${escapeHtml(t(`an.trackers.cat.${h.category}`))}</td><td class="num">${h.connections}</td><td class="num">${formatBytes(h.bytes)}</td></tr>`).join('');
      return `<section class="an-card"><header><strong>${escapeHtml(AnalysisView.appName(a.app))}</strong><span class="muted">${escapeHtml(t('an.trackers.summary', { count: a.trackers }))}</span></header><p>${cats}</p>
        <table class="an-table"><tbody>${hosts}</tbody></table></section>`;
    }).join('');
    return AnalysisView.intro('an.trackers.intro') + info + cards + `<p class="muted">${escapeHtml(t('an.trackers.update'))}</p>`;
  }

  // ---------- N1 ----------

  private async compare(): Promise<string> {
    const { a, b } = this.summaries;
    const slot = (id: 'a' | 'b', s: A.CaptureSummary | null) => `<div class="an-card"><header><strong>${id.toUpperCase()}</strong></header>
      ${s ? `<p>${escapeHtml(s.label || t('an.compare.unnamed'))}<br/><span class="muted">${escapeHtml(t('an.compare.facts', { packets: formatNumber(s.packets), connections: s.connections, bytes: formatBytes(s.bytes) }))}</span></p>` : `<p class="muted">${escapeHtml(t('an.compare.empty'))}</p>`}
      <div class="an-tools"><button type="button" data-save-summary="${id}">${escapeHtml(t('an.compare.useCurrent'))}</button>
      <button type="button" class="ghost" data-load-summary="${id}">${escapeHtml(t('an.compare.load'))}</button>
      ${s ? `<button type="button" class="ghost" data-export-summary="${id}">${escapeHtml(t('an.compare.export'))}</button>` : ''}</div></div>`;
    let result = '';
    if (a && b) {
      const c = await api.compare(a, b);
      const metric = (label: string, x: string, y: string) => `<tr><td>${escapeHtml(label)}</td><td class="num">${escapeHtml(x)}</td><td class="num">${escapeHtml(y)}</td></tr>`;
      const dash = (v: number | null, unit: string) => (v === null ? '–' : `${formatNumber(v, 1)} ${unit}`);
      const rowsFor = (title: string, rows: A.CompareRow[], fmt: (n: number) => string, country = false) => rows.length === 0 ? '' : `<h4>${escapeHtml(title)}</h4>
        <table class="an-table"><thead><tr><th></th><th class="num">A</th><th class="num">B</th><th class="num">Δ</th><th></th></tr></thead><tbody>${rows.slice(0, 15).map((r) =>
        `<tr class="cmp-${r.change}"><td>${escapeHtml(country ? `${countryName(r.key, getLanguage())} (${r.key})` : r.key || t('an.unknownApp'))}</td><td class="num">${fmt(r.a)}</td><td class="num">${fmt(r.b)}</td><td class="num">${escapeHtml(changeLabel(r.a, r.b))}</td><td><span class="an-tag">${escapeHtml(t(`an.compare.${r.change}`))}</span></td></tr>`).join('')}</tbody></table>`;
      result = `<table class="an-table"><thead><tr><th></th><th class="num">A</th><th class="num">B</th></tr></thead><tbody>
        ${metric(t('an.compare.duration'), formatDuration(c.a.durationSeconds), formatDuration(c.b.durationSeconds))}
        ${metric(t('an.compare.packets'), formatNumber(c.a.packets), formatNumber(c.b.packets))}
        ${metric(t('an.compare.connections'), String(c.a.connections), String(c.b.connections))}
        ${metric(t('an.compare.bytes'), formatBytes(c.a.bytes), formatBytes(c.b.bytes))}
        ${metric(t('an.compare.rtt'), dash(c.a.avgRttMs, 'ms'), dash(c.b.avgRttMs, 'ms'))}
        ${metric(t('an.compare.retrans'), dash(c.a.retransmissionPercent, '%'), dash(c.b.retransmissionPercent, '%'))}
        ${metric(t('an.compare.quality'), c.a.quality === null ? '–' : String(c.a.quality), c.b.quality === null ? '–' : String(c.b.quality))}</tbody></table>
        ${rowsFor(t('an.compare.apps'), c.apps, formatBytes)}${rowsFor(t('an.compare.countries'), c.countries, formatBytes, true)}${rowsFor(t('an.compare.domains'), c.domains, formatBytes)}${rowsFor(t('an.compare.protocols'), c.protocols, (n) => formatNumber(n))}`;
    }
    return AnalysisView.intro('an.compare.intro') + `<div class="an-two">${slot('a', a)}${slot('b', b)}</div>` + (a && b ? `<p class="muted">${escapeHtml(t('an.compare.inReport'))}</p>` : '') + result;
  }

  // ---------- P8 ----------

  private expert(r: A.ExpertReport): string {
    const sev = ['error', 'warning', 'note', 'chat'] as const;
    const totals = sev.map((s) => ({ s, n: r.counts.filter((c) => c.severity === s).reduce((x, c) => x + c.count, 0) }));
    const chips = `<div class="an-tools">${totals.map(({ s, n }) =>
      `<button type="button" class="an-chip sev-${s} ${this.expertSeverity === s ? 'active' : ''}" data-severity="${s}">${escapeHtml(t(`an.expert.sev.${s}`))} ${n}</button>`).join('')}
      <button type="button" class="ghost" data-severity="">${escapeHtml(t('an.expert.all'))}</button></div>`;
    if (r.counts.length === 0) return AnalysisView.intro('an.expert.intro') + chips + `<div class="an-ok">${escapeHtml(t('an.expert.none'))}</div>`;
    const summary = `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.expert.severity'))}</th><th>${escapeHtml(t('an.expert.group'))}</th><th>${escapeHtml(t('an.expert.what'))}</th><th class="num">${escapeHtml(t('an.expert.count'))}</th></tr></thead><tbody>${r.counts.map((c) =>
      `<tr><td><span class="an-chip sev-${c.severity}">${escapeHtml(t(`an.expert.sev.${c.severity}`))}</span></td><td>${escapeHtml(t(`an.expert.groups.${c.group}`))}</td><td>${escapeHtml(t(`an.expert.item.${c.key}`))}</td><td class="num">${c.count}</td></tr>`).join('')}</tbody></table>`;
    const items = `<h4>${escapeHtml(t('an.expert.details'))}</h4><table class="an-table"><tbody>${r.items.slice(0, 500).map((i) =>
      `<tr><td><span class="an-chip sev-${i.severity}">${escapeHtml(t(`an.expert.sev.${i.severity}`))}</span></td><td>${escapeHtml(t(`an.expert.item.${i.key}`))}${i.detail ? ` <span class="muted">${escapeHtml(i.detail)}</span>` : ''}</td><td>${AnalysisView.packetLink(i.packet)}</td></tr>`).join('')}</tbody></table>${r.truncated || r.items.length > 500 ? `<p class="muted">${escapeHtml(t('an.expert.truncated'))}</p>` : ''}`;
    return AnalysisView.intro('an.expert.intro') + chips + summary + items;
  }

  // ---------- P7 ----------

  private async stats(): Promise<string> {
    const picker = `<div class="an-tools">${STATS_KINDS.map((k) => `<button type="button" class="an-chip ${k === this.statsKind ? 'active' : ''}" data-stats="${k}">${escapeHtml(t(`an.stats.kind.${k}`))}</button>`).join('')}</div>`;
    const kind = this.statsKind;
    this.statsRows = [];
    let body = '';
    if (kind === 'hierarchy') {
      const rows = await api.stats<A.HierarchyNode[]>('hierarchy');
      const walk = (n: A.HierarchyNode, depth: number): Row[] => [{ protocol: n.protocol, depth, packets: n.packets, bytes: n.bytes }, ...n.children.flatMap((c) => walk(c, depth + 1))];
      this.statsRows = rows.flatMap((r) => walk(r, 0));
      const total = rows.reduce((s, r) => s + r.packets, 0) || 1;
      const flat = (n: A.HierarchyNode, depth: number): string =>
        `<tr><td style="padding-left:${8 + depth * 18}px">${escapeHtml(n.protocol)}</td><td class="num">${formatNumber(n.packets)}</td><td class="num">${(n.packets * 100 / total).toFixed(1)} %</td><td class="num">${formatBytes(n.bytes)}</td><td class="wide">${AnalysisView.bar(n.packets, total)}</td></tr>${n.children.map((c) => flat(c, depth + 1)).join('')}`;
      body = rows.length ? `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.stats.protocol'))}</th><th class="num">${escapeHtml(t('an.stats.packets'))}</th><th class="num">%</th><th class="num">${escapeHtml(t('an.total'))}</th><th></th></tr></thead><tbody>${rows.map((r) => flat(r, 0)).join('')}</tbody></table>` : AnalysisView.empty();
    } else if (kind === 'conversations') {
      const raw = await api.stats<A.ConversationRow[]>('conversations');
      this.statsRows = raw.map((r) => ({ transport: r.transport, a: r.a, b: r.b, packets: r.packets, bytesAtoB: r.bytesAtoB, bytesBtoA: r.bytesBtoA, durationSeconds: r.durationSeconds }));
      const rows = this.sorted(raw as unknown as Row[]) as unknown as A.ConversationRow[];
      const th = (key: string, label: string, num = false) => this.sortHeader(key, label, num);
      body = rows.length ? `<table class="an-table"><thead><tr>${th('transport', '')}${th('a', 'A')}${th('b', 'B')}${th('packets', t('an.stats.packets'), true)}${th('bytesAtoB', 'A→B', true)}${th('bytesBtoA', 'B→A', true)}${th('durationSeconds', t('an.stats.duration'), true)}</tr></thead><tbody>${rows.slice(0, 500).map((r) =>
        `<tr><td>${escapeHtml(r.transport.toUpperCase())}</td><td><button type="button" class="link" data-connection="${escapeHtml(r.key)}">${escapeHtml(r.a)}</button></td><td>${escapeHtml(r.b)}</td><td class="num">${formatNumber(r.packets)}</td><td class="num">${formatBytes(r.bytesAtoB)}</td><td class="num">${formatBytes(r.bytesBtoA)}</td><td class="num">${formatDuration(r.durationSeconds)}</td></tr>`).join('')}</tbody></table>` : AnalysisView.empty();
    } else if (kind === 'endpoints') {
      const raw = await api.stats<A.EndpointRow[]>('endpoints');
      this.statsRows = raw.map((r) => ({ address: r.address, name: r.name, country: r.country, packets: r.packets, bytesSent: r.bytesSent, bytesReceived: r.bytesReceived }));
      const rows = this.sorted(raw as unknown as Row[]) as unknown as A.EndpointRow[];
      const th = (key: string, label: string, num = false) => this.sortHeader(key, label, num);
      body = rows.length ? `<table class="an-table"><thead><tr>${th('address', t('an.stats.address'))}${th('name', t('an.stats.name'))}${th('country', '')}${th('packets', t('an.stats.packets'), true)}${th('bytesSent', t('an.sent'), true)}${th('bytesReceived', t('an.received'), true)}</tr></thead><tbody>${rows.slice(0, 500).map((r) =>
        `<tr><td><button type="button" class="link" data-filter="host:${escapeHtml(r.address)}">${escapeHtml(r.address)}</button></td><td>${escapeHtml(r.name ?? '')}</td><td>${AnalysisView.country(r.country)}</td><td class="num">${formatNumber(r.packets)}</td><td class="num">${formatBytes(r.bytesSent)}</td><td class="num">${formatBytes(r.bytesReceived)}</td></tr>`).join('')}</tbody></table>` : AnalysisView.empty();
    } else if (kind === 'lengths') {
      const rows = await api.stats<A.LengthBucket[]>('lengths');
      this.statsRows = rows.map((r) => ({ label: r.label, from: r.from, to: r.to, packets: r.packets }));
      const max = Math.max(...rows.map((r) => r.packets), 1);
      body = `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.stats.bytes'))}</th><th class="num">${escapeHtml(t('an.stats.packets'))}</th><th></th></tr></thead><tbody>${rows.map((r) => `<tr><td>${escapeHtml(r.label)}</td><td class="num">${formatNumber(r.packets)}</td><td class="wide">${AnalysisView.bar(r.packets, max)}</td></tr>`).join('')}</tbody></table>`;
    } else if (kind === 'dns') {
      const d = await api.stats<A.DnsStats>('dns');
      const list = (rows: A.NamedCount[]) => `<table class="an-table"><tbody>${rows.map((r) => `<tr><td>${escapeHtml(r.name)}</td><td class="num">${r.count}</td></tr>`).join('')}</tbody></table>`;
      body = `<p>${escapeHtml(t('an.stats.dnsSummary', { queries: d.queries, responses: d.responses, errors: d.errors, ms: d.avgResponseMs === null ? '–' : d.avgResponseMs.toFixed(1) }))}</p>
        <div class="an-two"><div><h4>${escapeHtml(t('an.stats.topNames'))}</h4>${list(d.topNames)}</div><div><h4>${escapeHtml(t('an.stats.codes'))}</h4>${list(d.responseCodes)}<h4>${escapeHtml(t('an.stats.types'))}</h4>${list(d.recordTypes)}</div></div>`;
    } else {
      const h = await api.stats<A.HttpStats>('http');
      const list = (rows: A.NamedCount[]) => `<table class="an-table"><tbody>${rows.map((r) => `<tr><td>${escapeHtml(r.name)}</td><td class="num">${r.count}</td></tr>`).join('')}</tbody></table>`;
      body = `<p>${escapeHtml(t('an.stats.httpSummary', { requests: h.requests, responses: h.responses }))}</p>
        <div class="an-two"><div><h4>${escapeHtml(t('an.stats.methods'))}</h4>${list(h.methods)}<h4>${escapeHtml(t('an.stats.status'))}</h4>${list(h.statusCodes)}</div><div><h4>${escapeHtml(t('an.stats.hosts'))}</h4>${list(h.hosts)}</div></div>`;
    }
    const exportBar = this.statsRows.length
      ? `<div class="an-tools"><span class="muted">${escapeHtml(t('an.stats.export'))}</span><button type="button" class="ghost" data-stats-export="csv">CSV</button><button type="button" class="ghost" data-stats-export="json">JSON</button></div>` : '';
    return AnalysisView.intro('an.stats.intro') + picker + exportBar + body;
  }

  private sorted(rows: Row[]): Row[] {
    return this.statsSort ? sortRows(rows, this.statsSort.key, this.statsSort.desc) : rows;
  }

  private sortHeader(key: string, label: string, num: boolean): string {
    const active = this.statsSort?.key === key;
    const arrow = active ? (this.statsSort!.desc ? ' ▼' : ' ▲') : '';
    return `<th class="${num ? 'num' : ''}" aria-sort="${active ? (this.statsSort!.desc ? 'descending' : 'ascending') : 'none'}"><button type="button" class="link" data-sort="${key}">${escapeHtml(label || key)}${arrow}</button></th>`;
  }

  private exportStats(format: 'csv' | 'json'): void {
    const name = `packwhisper-${this.statsKind}`;
    const rows = this.statsRows;
    if (format === 'csv') saveBlob(new Blob([toCsv(rows)], { type: 'text/csv;charset=utf-8' }), `${name}.csv`);
    else saveBlob(new Blob([toJson(rows)], { type: 'application/json' }), `${name}.json`);
  }

  // ---------- events ----------

  private async onClick(e: Event): Promise<void> {
    const el = (e.target as HTMLElement).closest<HTMLElement>('button, summary');
    if (!el) return;
    const d = el.dataset;
    if (d.privacyClear !== undefined) { await api.clearPrivacyHistory(); void this.render(); }
    else if (d.ioAdd !== undefined) { if (this.ioFilters.length < 4) this.ioFilters.push(''); void this.render(); }
    else if (d.packet) this.deps.gotoPacket(Number(d.packet));
    else if (d.connection) this.deps.gotoConnection(d.connection);
    else if (d.filter) this.deps.applyFilter(d.filter);
    else if (d.toggle) { if (!this.expanded.delete(d.toggle)) this.expanded.add(d.toggle); void this.render(); }
    else if (d.timeline !== undefined) this.deps.showChartsApps();
    else if (d.thReset !== undefined) { this.thresholds = {}; void this.render(); }
    else if (d.severity !== undefined) { this.expertSeverity = d.severity; void this.render(); }
    else if (d.healthClear !== undefined) { await api.clearHealthHistory(); void this.render(); }
    else if (d.statsExport) this.exportStats(d.statsExport as 'csv' | 'json');
    else if (d.sort) { this.statsSort = this.statsSort?.key === d.sort ? { key: d.sort, desc: !this.statsSort.desc } : { key: d.sort, desc: true }; void this.render(); }
    else if (d.stats) { this.statsSort = null; this.statsKind = d.stats as StatsKind; void this.render(); }
    else if (d.saveSummary) await this.saveSummary(d.saveSummary as 'a' | 'b');
    else if (d.loadSummary) this.loadSummary(d.loadSummary as 'a' | 'b');
    else if (d.exportSummary) this.exportSummary(d.exportSummary as 'a' | 'b');
  }

  private onChange(e: Event): void {
    const el = e.target as HTMLInputElement | HTMLSelectElement;
    if (el.dataset.range !== undefined) { this.appRange = Number(el.value); void this.render(); }
    else if (el.dataset.th) { this.thresholds = { ...this.thresholds, [el.dataset.th]: Number(el.value) }; void this.render(); }
    else if (el.dataset.dnsApp !== undefined) { this.dnsApp = el.value; void this.render(); }
    else if (el.dataset.site !== undefined) { this.site = el.value; void this.render(); }
    else if (el.dataset.ioFilter !== undefined) { this.ioFilters[Number(el.dataset.ioFilter)] = el.value; void this.render(); }
    else if (el.dataset.ioUnit !== undefined) { this.ioUnit = el.value as 'packets' | 'bytes'; void this.render(); }
    else if (el.dataset.qscope) { this.qualityScope = el.dataset.qscope as 'all' | 'connection'; void this.render(); }
  }

  private searchTimer: number | undefined;
  private onInput(e: Event): void {
    const el = e.target as HTMLInputElement;
    if (el.dataset.dnsSearch === undefined) return;
    this.dnsSearch = el.value;
    window.clearTimeout(this.searchTimer);
    this.searchTimer = window.setTimeout(() => {
      void this.render().then(() => {
        const box = this.body.querySelector<HTMLInputElement>('[data-dns-search]');
        if (box) { box.focus(); box.setSelectionRange(box.value.length, box.value.length); }
      });
    }, 250);
  }

  private async saveSummary(slot: 'a' | 'b'): Promise<void> {
    try {
      const label = t('an.compare.defaultLabel', { time: new Date().toLocaleString(getLanguage() === 'tr' ? 'tr-TR' : 'en-GB') });
      this.summaries[slot] = await api.summary(label);
      void this.render();
    } catch { this.deps.message(t('errors.generic'), 'error'); }
  }

  private exportSummary(slot: 'a' | 'b'): void {
    const s = this.summaries[slot];
    if (!s) return;
    saveBlob(new Blob([JSON.stringify(s, null, 2)], { type: 'application/json' }), `packwhisper-summary-${slot}.pwsummary.json`);
  }

  private loadSummary(slot: 'a' | 'b'): void {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = '.json,.pwsummary';
    input.addEventListener('change', () => {
      const file = input.files?.[0];
      if (!file) return;
      void file.text().then((text) => {
        try {
          this.summaries[slot] = parseSummary(text);
          void this.render();
        } catch { this.deps.message(t('an.compare.badFile'), 'error'); }
      });
    });
    input.click();
  }
}
