// Stage 11 — network tools (J1-J6): ping, traceroute, DNS resolver, local network, subnet calculator, IP info.
// Every tool runs only when the user presses its button; nothing happens in the background.
import { routeMapSvg } from './routeMap';
import { api, ApiError } from '../api';
import { escapeHtml } from '../format';
import { t } from '../i18n';
import { bitsDrawing, partsDrawing } from '../subnetDrawing';
import type { InventoryDevice, SpeedResult, WifiReport, DnsStep, DnsTrace, LanScan, LanSubnet, PingRun, SubnetInfo, SubnetResponse, ToolsStatus, TraceResponse } from '../toolsTypes';
import { theme } from './chartKit';

export const TOOL_TABS = ['ping', 'trace', 'dns', 'lan', 'subnet', 'ip', 'speed', 'wifi'] as const;
export type ToolTab = (typeof TOOL_TABS)[number];

/** Turns an i18n key from the server into text, or falls back to the key. */
const errText = (e: unknown): string => (e instanceof ApiError ? t(e.body.code) : t('errors.generic'));
const fmt = (v: number | null | undefined, digits = 1): string => (v == null ? '-' : v.toFixed(digits));

export function rttChartSvg(rtts: (number | null)[], width = 520, height = 140): string {
  if (rtts.length === 0) return '';
  const th = theme();
  const max = Math.max(1, ...rtts.filter((x): x is number => x != null)) * 1.15;
  const bw = (width - 40) / rtts.length;
  const bars = rtts.map((r, i) => {
    const x = 36 + i * bw;
    if (r == null) return `<text x="${x + bw / 2}" y="${height - 8}" text-anchor="middle" fill="${th.rst}" font-size="11">×</text>`;
    const h = Math.max(2, (r / max) * (height - 24));
    return `<rect x="${x + 1}" y="${height - 16 - h}" width="${Math.max(2, bw - 2)}" height="${h}" fill="${th.accent}"><title>${i + 1}: ${r} ms</title></rect>`;
  }).join('');
  return `<svg class="tool-chart" viewBox="0 0 ${width} ${height}" width="100%" height="${height}" role="img" aria-label="${escapeHtml(t('tools.ping.chart'))}">
    <line x1="34" y1="${height - 16}" x2="${width}" y2="${height - 16}" stroke="${th.border}"/>
    <text x="2" y="12" fill="${th.muted}" font-size="10">${fmt(max, 0)} ms</text>${bars}</svg>`;
}

export class ToolsView {
  private tab: ToolTab = 'ping';
  private status: ToolsStatus | null = null;
  private busy = false;
  private result = '';
  private lanSubnets: LanSubnet[] = [];
  private lanConsent = false;
  private speedConsent = false;
  /** Field values survive re-rendering (switching tabs, running a tool). */
  private readonly values: Record<string, string> = {};
  private started = false;

  constructor(private readonly host: HTMLElement) {}

  async show(): Promise<void> {
    if (!this.started) {
      this.started = true;
      try { this.status = await api.toolsStatus(); } catch { /* shown without data sources */ }
    }
    this.render();
  }

  retranslate(): void { if (this.started) this.render(); }

  private render(): void {
    this.host.innerHTML = `<aside class="lab-side tool-side">
      <h2>${escapeHtml(t('tools.title'))}</h2>
      <nav class="tool-tabs" role="tablist">${TOOL_TABS.map((k) =>
        `<button type="button" role="tab" data-tab="${k}" class="${k === this.tab ? 'active' : ''}" aria-selected="${k === this.tab}">${escapeHtml(t(`tools.tabs.${k}`))}</button>`).join('')}</nav>
      <div class="tool-form">${this.form()}</div>
      <p class="muted lab-note">${escapeHtml(t(`tools.${this.tab}.about`))}</p>
    </aside>
    <section class="lab-main tool-main" aria-live="polite">${this.result || `<p class="muted">${escapeHtml(t('tools.empty'))}</p>`}</section>`;
    this.host.querySelectorAll<HTMLButtonElement>('[data-tab]').forEach((b) => b.addEventListener('click', () => {
      this.tab = b.dataset.tab as ToolTab;
      this.result = '';
      this.render();
    }));
    this.bind();
  }

  private field(key: string, label: string, value: string, type = 'text', extra = ''): string {
    value = this.values[`${this.tab}.${key}`] ?? value;
    return `<label class="lab-field lab-wide"><span>${escapeHtml(label)}</span><input type="${type}" data-f="${key}" value="${escapeHtml(value)}" ${extra} /></label>`;
  }

  private form(): string {
    const run = (key = 'tools.run') => `<button type="button" class="primary" data-run ${this.busy ? 'disabled' : ''}>${escapeHtml(this.busy ? t('tools.running') : t(key))}</button>`;
    switch (this.tab) {
      case 'ping':
        return this.field('target', t('tools.target'), '1.1.1.1', 'text', 'placeholder="example.com"') +
          this.field('count', t('tools.ping.count'), '4', 'number', 'min="1" max="50"') +
          this.field('interval', t('tools.ping.interval'), '1000', 'number', 'min="200" max="5000" step="100"') +
          this.field('size', t('tools.ping.size'), '32', 'number', 'min="0" max="1400"') + run();
      case 'trace':
        return this.field('target', t('tools.target'), 'example.com') + this.field('hops', t('tools.trace.hops'), '30', 'number', 'min="1" max="30"') + run();
      case 'dns':
        return this.field('name', t('tools.dns.name'), 'www.example.com') +
          `<label class="lab-field lab-wide"><span>${escapeHtml(t('tools.dns.type'))}</span><select data-f="type">${['A', 'AAAA', 'NS', 'MX', 'TXT', 'CNAME', 'SOA', 'PTR'].map((x) => `<option ${x === (this.values['dns.type'] ?? 'A') ? 'selected' : ''}>${x}</option>`).join('')}</select></label>` + run();
      case 'lan':
        return `<p class="lab-note warn">${escapeHtml(t('tools.lan.warning'))}</p>
          <label class="lab-field lab-wide"><span>${escapeHtml(t('tools.lan.network'))}</span><select data-f="network">${this.lanSubnets.map((s) => `<option value="${escapeHtml(s.network)}">${escapeHtml(`${s.network}/${s.prefix} (${s.interface})`)}</option>`).join('') || `<option value="">${escapeHtml(t('tools.lan.none'))}</option>`}</select></label>
          <label class="lab-field lab-check-field"><span>${escapeHtml(t('tools.lan.consent'))}</span><input type="checkbox" data-consent ${this.lanConsent ? 'checked' : ''} /></label>` +
          run('tools.lan.scan');
      case 'subnet':
        return this.field('input', t('tools.subnet.input'), '192.168.1.0/24', 'text', 'placeholder="10.0.0.0/8"') +
          this.field('prefix', t('tools.subnet.divide'), '', 'number', 'min="1" max="128"') +
          `<label class="lab-field lab-wide"><span>${escapeHtml(t('tools.subnet.vlsm'))}</span><textarea data-f="vlsm" rows="4" placeholder="${escapeHtml(t('tools.subnet.vlsmHint'))}">${escapeHtml(this.values['subnet.vlsm'] ?? '')}</textarea></label>` + run('tools.subnet.calculate');
      case 'speed':
        return `<p class="lab-note warn">${escapeHtml(t('tools.speed.warning'))}</p>
          <label class="lab-field lab-check-field"><span>${escapeHtml(t('tools.speed.consent'))}</span><input type="checkbox" data-speed-consent ${this.speedConsent ? 'checked' : ''} /></label>` + run('tools.speed.start');
      case 'wifi':
        return run('tools.wifi.scan');
      default:
        return this.field('input', t('tools.ip.input'), '8.8.8.8') + run('tools.ip.describe');
    }
  }

  private val(key: string): string {
    return (this.host.querySelector<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>(`[data-f="${key}"]`)?.value ?? '').trim();
  }

  private bind(): void {
    this.host.querySelector<HTMLInputElement>('[data-consent]')?.addEventListener('change', (e) => { this.lanConsent = (e.target as HTMLInputElement).checked; });
    this.bindInventory();
    this.host.querySelector<HTMLInputElement>('[data-speed-consent]')?.addEventListener('change', (e) => { this.speedConsent = (e.target as HTMLInputElement).checked; });
    this.host.querySelector<HTMLButtonElement>('[data-run]')?.addEventListener('click', () => void this.run());
    this.host.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>('[data-f]').forEach((i) => {
      i.addEventListener('input', () => { this.values[`${this.tab}.${i.dataset.f}`] = i.value; });
      i.addEventListener('change', () => { this.values[`${this.tab}.${i.dataset.f}`] = i.value; });
    });
    this.host.querySelectorAll<HTMLInputElement>('input[data-f]').forEach((i) => i.addEventListener('keydown', (e) => { if (e.key === 'Enter') void this.run(); }));
    if (this.tab === 'lan' && this.lanSubnets.length === 0) {
      void api.lanSubnets().then((s) => { this.lanSubnets = s; if (this.tab === 'lan' && !this.busy) this.render(); }).catch(() => { /* none */ });
    }
  }

  private async run(): Promise<void> {
    if (this.busy) return;
    const tab = this.tab;
    const inputs = { target: this.val('target'), count: Number(this.val('count')), interval: Number(this.val('interval')), size: Number(this.val('size')), hops: Number(this.val('hops')),
      name: this.val('name'), type: this.val('type'), network: this.val('network'), input: this.val('input'), prefix: this.val('prefix'), vlsm: this.val('vlsm') };
    this.busy = true;
    this.result = `<p class="muted">${escapeHtml(t('tools.running'))}</p>`;
    this.render();
    try {
      switch (tab) {
        case 'ping': this.result = this.pingHtml(await api.ping(inputs.target, inputs.count || 4, inputs.interval || 1000, inputs.size || 32)); break;
        case 'trace': this.result = this.traceHtml(await api.traceroute(inputs.target, inputs.hops || 30)); break;
        case 'dns': this.result = this.dnsHtml(await api.dnsResolve(inputs.name, inputs.type || 'A')); break;
        case 'lan': this.result = this.lanHtml(await api.lanScan(inputs.network || null, this.lanConsent)); break;
        case 'subnet': this.result = this.subnetHtml(await api.subnet({
          input: inputs.input,
          newPrefix: inputs.prefix ? Number(inputs.prefix) : undefined,
          requests: inputs.vlsm ? parseVlsm(inputs.vlsm) : undefined,
        })); break;
        case 'speed':
          if (!this.speedConsent) { this.result = `<p class="tool-error">${escapeHtml(t('tools.speed.needConsent'))}</p>`; break; }
          this.result = this.speedHtml(await api.speedTest()); break;
        case 'wifi': this.result = this.wifiHtml(await api.wifiScan()); break;
        default: this.result = this.ipHtml(await api.ipInfo(inputs.input));
      }
    } catch (e) {
      this.result = `<p class="tool-error">${escapeHtml(errText(e))}</p>`;
    }
    this.busy = false;
    if (this.tab === tab) this.render();
  }

  // ----- results -----

  private wifiHtml(r: WifiReport): string {
    if (r.error) return `<p class="tool-error">${escapeHtml(t(r.error))}</p>`;
    const th = theme();
    const bars = (list: WifiReport['channels24']): string => {
      const max = Math.max(1, ...list.map((c) => c.networks + c.overlapping));
      return `<svg class="tool-chart" viewBox="0 0 ${list.length * 28 + 10} 110" width="100%" height="110" role="img" aria-label="${escapeHtml(t('tools.wifi.chart'))}">${list.map((c, i) => {
        const h = (c.networks / max) * 70, o = (c.overlapping / max) * 70;
        return `<rect x="${8 + i * 28}" y="${85 - h - o}" width="20" height="${o}" fill="${th.muted}"><title>${escapeHtml(t('tools.wifi.overlap', { n: c.overlapping }))}</title></rect>
          <rect x="${8 + i * 28}" y="${85 - h}" width="20" height="${h}" fill="${th.accent}"><title>${escapeHtml(t('tools.wifi.onChannel', { n: c.networks }))}</title></rect>
          <text x="${18 + i * 28}" y="100" text-anchor="middle" font-size="10" fill="${th.muted}">${c.channel}</text>`;
      }).join('')}</svg>`;
    };
    const rows = r.networks.map((a) => `<tr class="${a.ssid === r.connectedSsid ? 'lab-current' : ''}"><td>${escapeHtml(a.ssid)}</td><td class="num">${a.signalPercent}%</td><td class="num">${a.channel}</td><td>${a.band} GHz</td><td>${escapeHtml(a.radio ?? '-')}</td><td>${escapeHtml(a.security ?? '-')}</td></tr>`).join('');
    return `${r.suggestedChannel24 ? `<p>${escapeHtml(t('tools.wifi.suggest', { channel: r.suggestedChannel24 }))}</p>` : ''}
      <h3>2.4 GHz</h3>${bars(r.channels24)}${r.channels5.some((c) => c.networks > 0) ? `<h3>5 GHz</h3>${bars(r.channels5.filter((c) => c.networks > 0))}` : ''}
      <table class="lab-table"><thead><tr><th>SSID</th><th>${escapeHtml(t('tools.wifi.signal'))}</th><th>${escapeHtml(t('tools.wifi.channel'))}</th><th>${escapeHtml(t('tools.wifi.band'))}</th><th>${escapeHtml(t('tools.wifi.radio'))}</th><th>${escapeHtml(t('tools.wifi.security'))}</th></tr></thead><tbody>${rows}</tbody></table>
      <p class="muted">${escapeHtml(t('tools.wifi.note'))}</p>`;
  }

  private speedHtml(r: SpeedResult): string {
    if (r.error) return `<p class="tool-error">${escapeHtml(t('tools.speed.failed', { error: r.error }))}</p>`;
    const lat = (l: SpeedResult['idle'] | null): string => (l ? `${fmt(l.medianMs)} ms (±${fmt(l.jitterMs)})` : '-');
    return `<h3>${escapeHtml(t('tools.speed.grade', { grade: r.grade }))}</h3>
      <table class="lab-table"><tbody>
        <tr><td>${escapeHtml(t('tools.speed.down'))}</td><td>${fmt(r.downloadMbps)} Mbit/s</td></tr>
        <tr><td>${escapeHtml(t('tools.speed.up'))}</td><td>${fmt(r.uploadMbps)} Mbit/s</td></tr>
        <tr><td>${escapeHtml(t('tools.speed.idle'))}</td><td>${lat(r.idle)}</td></tr>
        <tr><td>${escapeHtml(t('tools.speed.loadedDown'))}</td><td>${lat(r.loadedDown)}</td></tr>
        <tr><td>${escapeHtml(t('tools.speed.loadedUp'))}</td><td>${lat(r.loadedUp)}</td></tr>
        <tr><td>${escapeHtml(t('tools.speed.bloat'))}</td><td>${r.bufferbloatMs == null ? '-' : `+${fmt(r.bufferbloatMs, 0)} ms`}</td></tr></tbody></table>
      <p class="muted">${escapeHtml(t(`tools.speed.advice.${r.grade === 'A+' || r.grade === 'A' ? 'good' : r.grade === 'B' ? 'ok' : 'bad'}`))}</p>`;
  }

  private pingHtml(r: PingRun): string {
    const s = r.stats;
    return `<h3>${escapeHtml(t('tools.ping.result', { target: r.target, address: r.address }))}</h3>
      <table class="lab-table"><tbody>
        <tr><td>${escapeHtml(t('tools.ping.sent'))}</td><td>${s.sent}</td><td>${escapeHtml(t('tools.ping.received'))}</td><td>${s.received}</td><td>${escapeHtml(t('tools.ping.loss'))}</td><td>${fmt(s.lossPercent)}%</td></tr>
        <tr><td>min</td><td>${fmt(s.min)} ms</td><td>${escapeHtml(t('tools.ping.avg'))}</td><td>${fmt(s.avg)} ms</td><td>max</td><td>${fmt(s.max)} ms</td></tr>
        <tr><td>${escapeHtml(t('tools.ping.jitter'))}</td><td>${fmt(s.jitter)} ms</td><td>${escapeHtml(t('tools.ping.stddev'))}</td><td>${fmt(s.stdDev)} ms</td><td></td><td></td></tr></tbody></table>
      ${rttChartSvg(r.replies.map((x) => (x.status === 'ok' ? x.rttMs : null)))}
      <table class="lab-table"><thead><tr><th>#</th><th>${escapeHtml(t('tools.ping.reply'))}</th><th>RTT</th><th>TTL</th></tr></thead><tbody>${r.replies.map((x, i) =>
        `<tr><td>${i + 1}</td><td>${escapeHtml(x.status === 'ok' ? (x.from ?? '') : t(`tools.status.${x.status}`))}</td><td>${x.status === 'ok' ? `${x.rttMs} ms` : '-'}</td><td>${x.ttl ?? '-'}</td></tr>`).join('')}</tbody></table>
      <p class="muted lab-note">${escapeHtml(t('tools.packetsNote'))}</p>`;
  }

  private traceHtml(r: TraceResponse): string {
    const countries = r.hops.map((h) => h.country).filter((c): c is string => !!c);
    const path = countries.filter((c, i) => c !== countries[i - 1]);
    return `<h3>${escapeHtml(t('tools.trace.result', { target: r.target, address: r.address }))}</h3>
      <table class="lab-table"><thead><tr><th>#</th><th>${escapeHtml(t('tools.trace.host'))}</th><th>${escapeHtml(t('tools.trace.country'))}</th><th>RTT</th></tr></thead><tbody>${r.hops.map((h) =>
        `<tr><td>${h.hop}</td><td>${h.silent ? '* * *' : escapeHtml(h.name ? `${h.name} (${h.address})` : (h.address ?? ''))}</td><td>${escapeHtml(h.country ?? '')}</td><td>${h.rtts.map((x) => (x == null ? '*' : `${x} ms`)).join('  ')}</td></tr>`).join('')}</tbody></table>
      ${path.length > 0 ? `<div class="route-map-box">${routeMapSvg(path)}</div>` : ''}
      ${path.length > 1 ? `<p class="tool-route">${escapeHtml(t('tools.trace.route'))}: ${path.map(escapeHtml).join(' → ')}</p>` : ''}
      <p class="muted lab-note">${escapeHtml(r.reached ? t('tools.trace.reached') : t('tools.trace.notReached'))}</p>`;
  }

  private dnsHtml(r: DnsTrace): string {
    if (r.errorKey && r.steps.length === 0) return `<p class="tool-error">${escapeHtml(t(r.errorKey))}</p>`;
    const rec = (x: { name: string; type: string; ttl: number; data: string }) => `<code>${escapeHtml(`${x.name} ${x.ttl} ${x.type} ${x.data}`)}</code>`;
    const step = (s: DnsStep) => `<li class="dns-step dns-${s.outcome}">
      <div class="dns-head"><b>${s.index}.</b> ${escapeHtml(t('tools.dns.asks', { server: s.serverName ? `${s.serverName} (${s.server})` : s.server, name: s.queryName, type: s.queryType, transport: s.transport.toUpperCase() }))}</div>
      <div class="dns-out">${escapeHtml(t(`tools.dns.outcome.${s.outcome}`))}</div>
      ${s.answers.length ? `<div class="dns-recs"><span>${escapeHtml(t('tools.dns.answer'))}</span>${s.answers.map(rec).join('')}</div>` : ''}
      ${s.authority.length ? `<div class="dns-recs"><span>${escapeHtml(t('tools.dns.authority'))}</span>${s.authority.map(rec).join('')}</div>` : ''}
      ${s.additional.length ? `<div class="dns-recs"><span>${escapeHtml(t('tools.dns.additional'))}</span>${s.additional.slice(0, 8).map(rec).join('')}</div>` : ''}</li>`;
    const verdict = r.result === 'answer' ? r.final.map(rec).join('') : escapeHtml(t(r.errorKey ?? `tools.dns.outcome.${r.result}`));
    return `<h3>${escapeHtml(t('tools.dns.result', { name: r.name, type: r.type }))}</h3><ol class="dns-steps">${r.steps.map(step).join('')}</ol>
      <div class="dns-final">${verdict}</div>`;
  }

  private lanHtml(r: LanScan): string {
    if (r.errorKey) return `<p class="tool-error">${escapeHtml(t(r.errorKey))}</p>`;
    const fresh = new Set(r.newMacs ?? []);
    const known = new Map((r.inventory ?? []).map((d) => [d.mac, d]));
    const seen = new Set(r.devices.map((d) => d.mac.toLowerCase().replace(/-/g, ':')));
    const edit = (d: InventoryDevice | undefined): string => d
      ? `<input type="text" data-inv-name="${escapeHtml(d.mac)}" maxlength="60" value="${escapeHtml(d.name ?? '')}" placeholder="${escapeHtml(t('tools.lan.namePlaceholder'))}" aria-label="${escapeHtml(t('tools.lan.myName'))}" />
         <input type="text" data-inv-note="${escapeHtml(d.mac)}" maxlength="300" value="${escapeHtml(d.note ?? '')}" placeholder="${escapeHtml(t('tools.lan.notePlaceholder'))}" aria-label="${escapeHtml(t('tools.lan.myNote'))}" />` : '';
    const rows = r.devices.map((d) => {
      const inv = known.get(d.mac.toLowerCase().replace(/-/g, ':'));
      return `<tr><td>${escapeHtml(d.address)}${d.isSelf ? ` (${escapeHtml(t('tools.lan.self'))})` : ''}${inv && fresh.has(inv.mac) ? ` <span class="badge warn">${escapeHtml(t('tools.lan.new'))}</span>` : ''}</td><td><code>${escapeHtml(d.mac)}</code></td><td>${escapeHtml(d.vendor ?? '')}</td><td>${escapeHtml(d.hostName ?? '')}</td><td>${escapeHtml(t(`tools.lan.kinds.${d.kind}`))}</td><td>${edit(inv)}</td></tr>`;
    }).join('');
    const away = (r.inventory ?? []).filter((d) => !seen.has(d.mac));
    const awayRows = away.map((d) => `<tr><td>${escapeHtml(d.name ?? d.hostName ?? d.lastAddress)}</td><td><code>${escapeHtml(d.mac)}</code></td><td>${escapeHtml(d.vendor ?? '')}</td><td>${escapeHtml(d.lastSeen.slice(0, 10))}</td>
      <td><button type="button" class="ghost" data-inv-remove="${escapeHtml(d.mac)}">${escapeHtml(t('tools.lan.forget'))}</button></td></tr>`).join('');
    return `<h3>${escapeHtml(t('tools.lan.result', { subnet: r.subnet, count: String(r.devices.length), probed: String(r.probed) }))}</h3>
      ${fresh.size > 0 ? `<p class="warn-note">${escapeHtml(t('tools.lan.newDevices', { count: String(fresh.size) }))}</p>` : ''}
      <table class="lab-table"><thead><tr><th>IP</th><th>MAC</th><th>${escapeHtml(t('tools.lan.vendor'))}</th><th>${escapeHtml(t('tools.lan.name'))}</th><th>${escapeHtml(t('tools.lan.kind'))}</th><th>${escapeHtml(t('tools.lan.mine'))}</th></tr></thead><tbody>${rows}</tbody></table>
      ${away.length ? `<h3>${escapeHtml(t('tools.lan.notSeen'))}</h3><table class="lab-table"><thead><tr><th>${escapeHtml(t('tools.lan.name'))}</th><th>MAC</th><th>${escapeHtml(t('tools.lan.vendor'))}</th><th>${escapeHtml(t('tools.lan.lastSeen'))}</th><th></th></tr></thead><tbody>${awayRows}</tbody></table>` : ''}
      <p><button type="button" class="ghost" data-inv-clear>${escapeHtml(t('tools.lan.forgetAll'))}</button></p>
      <p class="muted lab-note">${escapeHtml(t('tools.lan.note'))} ${escapeHtml(t('tools.lan.inventoryNote'))} ${escapeHtml(this.status?.ouiAttribution ?? '')}</p>`;
  }

  /** Saves a typed name or note, forgets one device or all of them. */
  private bindInventory(): void {
    const save = (mac: string): void => {
      const name = this.host.querySelector<HTMLInputElement>(`[data-inv-name="${CSS.escape(mac)}"]`)?.value ?? '';
      const note = this.host.querySelector<HTMLInputElement>(`[data-inv-note="${CSS.escape(mac)}"]`)?.value ?? '';
      void api.inventoryEdit(mac, name, note).catch(() => undefined);
    };
    this.host.querySelectorAll<HTMLInputElement>('[data-inv-name], [data-inv-note]').forEach((i) => i.addEventListener('change', () => save(i.dataset.invName ?? i.dataset.invNote!)));
    this.host.querySelectorAll<HTMLButtonElement>('[data-inv-remove]').forEach((b) => b.addEventListener('click', () => { void api.inventoryRemove(b.dataset.invRemove!).then(() => { b.closest('tr')?.remove(); }); }));
    this.host.querySelector<HTMLButtonElement>('[data-inv-clear]')?.addEventListener('click', () => { void api.inventoryClear().then(() => { this.result = `<p class="muted">${escapeHtml(t('tools.lan.forgotten'))}</p>`; this.render(); }); });
  }

  private subnetHtml(r: SubnetResponse): string {
    const row = (k: string, v: string) => `<tr><th>${escapeHtml(t(`tools.subnet.f.${k}`))}</th><td><code>${escapeHtml(v)}</code></td></tr>`;
    const s = r.subnet;
    const main = `<table class="lab-table"><tbody>${row('network', `${s.network}/${s.prefix}`)}${row('netmask', s.netmask)}${row('wildcard', s.wildcard)}${s.broadcast ? row('broadcast', s.broadcast) : ''}${row('first', s.firstUsable)}${row('last', s.lastUsable)}${row('total', s.totalAddresses)}${row('usable', s.usableHosts)}${row('binAddr', s.binaryAddress)}${row('binMask', s.binaryMask)}</tbody></table>`;
    let split = '';
    if (r.split) {
      split = r.split.errorKey || r.split.error
        ? `<p class="tool-error">${escapeHtml(t(r.split.errorKey ?? 'errors.generic'))}</p>`
        : `<h3>${escapeHtml(t('tools.subnet.parts'))}</h3><table class="lab-table"><thead><tr><th>${escapeHtml(t('tools.subnet.name'))}</th><th>${escapeHtml(t('tools.subnet.f.network'))}</th><th>${escapeHtml(t('tools.subnet.f.first'))} – ${escapeHtml(t('tools.subnet.f.last'))}</th><th>${escapeHtml(t('tools.subnet.f.usable'))}</th></tr></thead><tbody>${r.split.parts.map((p) => partRow(p.name, p.subnet)).join('')}</tbody></table>`;
    }
    const bits = bitsDrawing(s.binaryAddress, s.prefix, { network: t('tools.subnet.draw.network'), host: t('tools.subnet.draw.host') });
    const blocks = r.split && !r.split.errorKey && !r.split.error && r.split.parts.length > 0
      ? `<h3>${escapeHtml(t('tools.subnet.draw.parts'))}</h3>${partsDrawing(s, r.split.parts, t('tools.subnet.draw.free'))}`
      : '';
    return `<h3>${escapeHtml(s.input || `${s.address}/${s.prefix}`)}</h3><h3>${escapeHtml(t('tools.subnet.draw.bits'))}</h3>${bits}${main}${split}${blocks}`;
  }

  private ipHtml(r: import('../toolsTypes').IpInfoResult): string {
    const row = (k: string, v: string) => `<tr><th>${escapeHtml(t(`tools.ip.f.${k}`))}</th><td><code>${escapeHtml(v)}</code></td></tr>`;
    return `<h3>${escapeHtml(r.address)}</h3><table class="lab-table"><tbody>${row('kind', t(`tools.ip.kinds.${r.kind}`))}${row('version', `IPv${r.version}`)}
      ${r.country ? row('country', r.country) : ''}${r.reverseName ? row('reverse', r.reverseName) : ''}${row('binary', r.binary)}${row('hex', r.hex)}${row('subnet', r.subnet)}</tbody></table>
      <p class="muted lab-note">${escapeHtml(t(r.isPublic ? 'tools.ip.publicNote' : 'tools.ip.privateNote'))} ${escapeHtml(this.status?.geoAttribution ?? '')}</p>`;
  }
}

function partRow(name: string, s: SubnetInfo): string {
  return `<tr><td>${escapeHtml(name)}</td><td><code>${escapeHtml(`${s.network}/${s.prefix}`)}</code></td><td><code>${escapeHtml(`${s.firstUsable} – ${s.lastUsable}`)}</code></td><td>${escapeHtml(s.usableHosts)}</td></tr>`;
}

/** "Sales 100" lines (or "Sales,100") for the VLSM planner. */
export function parseVlsm(text: string): { name: string; hosts: number }[] {
  return text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean).map((l, i) => {
    const m = /^(.*?)[\s,;:]+(\d+)$/.exec(l) ?? /^()(\d+)$/.exec(l);
    return m ? { name: m[1]!.trim() || `#${i + 1}`, hosts: Number(m[2]) } : null;
  }).filter((x): x is { name: string; hosts: number } => x !== null);
}
