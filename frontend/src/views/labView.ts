// Stage 9 — laboratory I: TCP Reno / algorithm race (D1, D2), Go-Back-N vs Selective Repeat (D3), stop-and-wait (D4),
// parameter panel with presets (D5), scenario files (D6) and step-by-step mode (D7).
// Everything on this page is a simulation computed from the parameters; no captured data is used.
import { api, ApiError } from '../api';
import { escapeHtml } from '../format';
import { t } from '../i18n';
import { saveBlob } from '../exportImage';
import {
  ARQ_FIELDS, TCP_FIELDS, LOST_FRACTION, arqSteps, clampStep, formatMs, isExtraKind, isTcpKind, niceTicks, packetProgress,
  readField, scale, scenarioFileName, scenarioJson, tcpSteps, toPercent,
} from '../labHelpers';
import type { ParamSpec, Step } from '../labHelpers';
import type { ArqParams, ArqResult, LabKind, Preset, Scenario, TcpAlgorithm, TcpParams, TcpResult } from '../labTypes';
import { SERIES_COLORS, theme } from './chartKit';
import { createExperiments } from './labExperiments';
import type { Experiment } from './labExperiments';

const KINDS: LabKind[] = ['reno', 'race', 'window', 'saw', 'routing', 'nat', 'switch', 'mac', 'dns', 'http', 'tls', 'spoof'];
/** Experiments computed in the UI that have no scenario file. */
const LOCAL_ONLY: LabKind[] = ['tls', 'spoof'];
/** Experiments whose result depends on a seed (routing and DNS are plain calculations). */
/** Experiments whose steps have no time in milliseconds (rounds, ticks). */
const NO_TIME: LabKind[] = ['routing', 'mac', 'spoof'];
const SEEDED: LabKind[] = ['reno', 'race', 'window', 'saw', 'nat', 'switch', 'mac', 'http'];
const ALGORITHMS: TcpAlgorithm[] = ['tahoe', 'reno', 'cubic'];
const raceColors = (): Record<TcpAlgorithm, string> => ({ tahoe: SERIES_COLORS[2]!, reno: SERIES_COLORS[0]!, cubic: SERIES_COLORS[1]! });

const DEFAULT_TCP: TcpParams = { segments: 300, mss: 1460, rttMs: 100, lossRate: 0, bandwidthMbps: 10, bufferPackets: 50, initialSsthresh: 64, initialCwnd: 1, rtoMs: 0, seed: 1 };
const DEFAULT_ARQ: ArqParams = { segments: 12, windowSize: 4, rttMs: 100, txMs: 10, lossRate: 0.2, timeoutMs: 0, seed: 1 };

export class LabView {
  private kind: LabKind = 'reno';
  private algorithm: TcpAlgorithm = 'reno';
  private name = '';
  private tcp: TcpParams = { ...DEFAULT_TCP };
  private arq: ArqParams = { ...DEFAULT_ARQ };
  private presets: Preset[] = [];
  private tcpResults: TcpResult[] = [];
  private arqResults: ArqResult[] = [];
  private steps: Step[] = [];
  private stepMode = false;
  private onlyImportant = true;
  private step = 0;
  private error: string | null = null;
  private timer: number | undefined;
  private runId = 0;
  private started = false;
  private readonly experiments = createExperiments();

  constructor(private readonly host: HTMLElement) {}

  /** Called when the laboratory mode is shown. */
  async show(): Promise<void> {
    if (!this.started) {
      this.started = true;
      try { this.presets = await api.simPresets(); } catch { this.presets = []; }
      this.renderAll();
      await this.run();
    }
  }

  retranslate(): void {
    if (this.started) this.renderAll();
  }

  /** The laboratory II experiment on screen, if the chosen kind is one of them. */
  private get exp(): Experiment | null {
    return isExtraKind(this.kind) ? this.experiments[this.kind] ?? null : null;
  }

  // ---------- running ----------

  private schedule(): void {
    window.clearTimeout(this.timer);
    this.timer = window.setTimeout(() => void this.run(), 200);
  }

  private async run(): Promise<void> {
    const id = ++this.runId;
    try {
      if (this.exp) await this.exp.run();
      else if (this.kind === 'reno') this.tcpResults = [await api.simTcpRun(this.tcp, this.algorithm)];
      else if (this.kind === 'race') this.tcpResults = await api.simTcpRace(this.tcp);
      else if (this.kind === 'window') this.arqResults = await api.simArqCompare(this.arq);
      else this.arqResults = [await api.simArqRun(this.arq, 'stopAndWait')];
      if (id !== this.runId) return;
      this.error = null;
    } catch (e) {
      if (id !== this.runId) return;
      this.error = e instanceof ApiError ? e.body.code : 'errors.generic';
    }
    this.rebuildSteps();
    this.renderMain();
  }

  private rebuildSteps(): void {
    if (this.exp) this.steps = this.exp.steps(this.onlyImportant);
    else if (this.kind === 'reno') this.steps = tcpSteps(this.tcpResults[0]?.events ?? [], this.onlyImportant);
    else if (isTcpKind(this.kind)) this.steps = [];
    else this.steps = arqSteps(this.arqResults, this.onlyImportant);
    this.step = clampStep(this.step, this.steps.length);
  }

  private get canStep(): boolean {
    return this.kind !== 'race';
  }

  // ---------- form ----------

  private renderAll(): void {
    this.host.innerHTML = `
      <aside class="lab-side" data-lab-side></aside>
      <section class="lab-main" data-lab-main></section>`;
    this.renderSide();
    this.renderMain();
  }

  private renderSide(): void {
    const side = this.host.querySelector<HTMLElement>('[data-lab-side]')!;
    const exp = this.exp;
    const fields = exp ? [] : isTcpKind(this.kind) ? TCP_FIELDS : ARQ_FIELDS.filter((f) => !(this.kind === 'saw' && f.key === 'windowSize'));
    const source = (isTcpKind(this.kind) ? this.tcp : this.arq) as unknown as Record<string, number>;
    const group = isTcpKind(this.kind) ? 'tcp' : 'arq';
    side.innerHTML = `
      <h2>${escapeHtml(t('lab.title'))}</h2>
      <label class="lab-field"><span>${escapeHtml(t('lab.experiment'))}</span>
        <select data-kind>${KINDS.map((k) => `<option value="${k}" ${k === this.kind ? 'selected' : ''}>${escapeHtml(t(`lab.kinds.${k}`))}</option>`).join('')}</select></label>
      <p class="muted lab-hint">${escapeHtml(t(`lab.kindHints.${this.kind}`))}</p>
      ${this.kind === 'reno' ? `<label class="lab-field"><span>${escapeHtml(t('lab.algorithm'))}</span>
        <select data-algorithm>${ALGORITHMS.map((a) => `<option value="${a}" ${a === this.algorithm ? 'selected' : ''}>${escapeHtml(t(`lab.algorithms.${a}`))}</option>`).join('')}</select></label>` : ''}
      ${exp ? '' : `<label class="lab-field"><span>${escapeHtml(t('lab.preset'))}</span>
        <select data-preset><option value="">${escapeHtml(t('lab.presetNone'))}</option>${this.presets.map((p) => `<option value="${escapeHtml(p.id)}">${escapeHtml(t(`lab.presets.${p.id}`))}</option>`).join('')}</select></label>`}
      <h3>${escapeHtml(t('lab.parameters'))}</h3>
      ${exp ? exp.fields() : fields.map((f) => this.fieldHtml(group, f, source[f.key] ?? 0)).join('')}
      ${SEEDED.includes(this.kind) ? `<button type="button" class="ghost" data-random-seed>${escapeHtml(t('lab.randomSeed'))}</button>` : ''}
      <h3>${escapeHtml(t('lab.scenario'))}</h3>
      <label class="lab-field"><span>${escapeHtml(t('lab.scenarioName'))}</span><input type="text" data-name maxlength="120" value="${escapeHtml(this.name)}" /></label>
      <div class="lab-buttons">
        <button type="button" class="ghost" data-save-scenario ${LOCAL_ONLY.includes(this.kind) ? 'disabled' : ''}>${escapeHtml(t('lab.saveScenario'))}</button>
        <button type="button" class="ghost" data-open-scenario ${LOCAL_ONLY.includes(this.kind) ? 'disabled' : ''}>${escapeHtml(t('lab.openScenario'))}</button>
        <input type="file" data-scenario-file accept=".pwscenario,.json,application/json" hidden />
      </div>
      <p class="muted lab-hint">${escapeHtml(t('lab.scenarioHint'))}</p>`;

    side.querySelector<HTMLSelectElement>('[data-kind]')!.addEventListener('change', (e) => {
      this.kind = (e.target as HTMLSelectElement).value as LabKind;
      this.stepMode = false;
      this.step = 0;
      this.tcpResults = [];
      this.arqResults = [];
      this.steps = [];
      this.renderSide();
      this.renderMain();
      void this.run();
    });
    side.querySelector<HTMLSelectElement>('[data-algorithm]')?.addEventListener('change', (e) => {
      this.algorithm = (e.target as HTMLSelectElement).value as TcpAlgorithm;
      this.schedule();
    });
    side.querySelector<HTMLSelectElement>('[data-preset]')?.addEventListener('change', (e) => {
      const preset = this.presets.find((p) => p.id === (e.target as HTMLSelectElement).value);
      if (!preset) return;
      this.tcp = { ...preset.tcp, seed: this.tcp.seed };
      this.arq = { ...preset.arq, seed: this.arq.seed };
      this.renderSide();
      void this.run();
    });
    exp?.bindFields(side, (redraw) => { if (redraw) { this.renderSide(); this.renderMain(); } this.schedule(); });
    if (!exp) side.querySelectorAll<HTMLInputElement>('input[data-field]').forEach((input) => {
      input.addEventListener('input', () => {
        const spec = (isTcpKind(this.kind) ? TCP_FIELDS : ARQ_FIELDS).find((f) => f.key === input.dataset.field)!;
        const target = (isTcpKind(this.kind) ? this.tcp : this.arq) as unknown as Record<string, number>;
        target[spec.key] = readField(input.value, spec, target[spec.key] ?? 0);
        this.schedule();
      });
    });
    side.querySelector('[data-random-seed]')?.addEventListener('click', () => {
      const seed = 1 + Math.floor(Math.random() * 1_000_000);
      this.tcp = { ...this.tcp, seed };
      this.arq = { ...this.arq, seed };
      for (const e of Object.values(this.experiments)) e.reseed(seed);
      this.renderSide();
      void this.run();
    });
    side.querySelector<HTMLInputElement>('[data-name]')!.addEventListener('input', (e) => { this.name = (e.target as HTMLInputElement).value; });
    side.querySelector('[data-save-scenario]')!.addEventListener('click', () => this.saveScenario());
    const file = side.querySelector<HTMLInputElement>('[data-scenario-file]')!;
    side.querySelector('[data-open-scenario]')!.addEventListener('click', () => file.click());
    file.addEventListener('change', () => void this.openScenario(file));
  }

  private fieldHtml(group: string, f: ParamSpec, value: number): string {
    const shown = f.percent ? toPercent(value) : value;
    const hintKey = `lab.fieldHints.${group}.${f.key}`;
    return `<label class="lab-field" title="${escapeHtml(t(hintKey))}"><span>${escapeHtml(t(`lab.fields.${group}.${f.key}`))}</span>
      <input type="number" data-field="${f.key}" min="${f.min}" max="${f.max}" step="${f.step}" value="${shown}" /></label>`;
  }

  // ---------- scenario files (D6) ----------

  private currentScenario(): Scenario {
    const extra = Object.values(this.experiments).reduce<Partial<Scenario>>((acc, e) => ({ ...acc, ...e.collect() }), {});
    return { kind: this.kind, name: this.name, algorithm: this.algorithm, tcp: this.tcp, arq: this.arq, ...extra };
  }

  private saveScenario(): void {
    // An explicit user action: the file holds only the experiment and its numbers.
    const s = this.currentScenario();
    saveBlob(new Blob([scenarioJson(s)], { type: 'application/json' }), scenarioFileName(s));
  }

  private async openScenario(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    try {
      if (file.size > 64 * 1024) throw new ApiError(400, { code: 'lab.errors.tooBig' });
      const s = await api.simOpenScenario(await file.text());
      this.kind = s.kind;
      this.name = s.name ?? '';
      this.algorithm = s.algorithm;
      this.tcp = s.tcp;
      this.arq = s.arq;
      for (const e of Object.values(this.experiments)) e.apply(s);
      this.stepMode = false;
      this.step = 0;
      this.error = null;
      this.renderSide();
      await this.run();
    } catch (e) {
      this.error = e instanceof ApiError ? e.body.code : 'lab.errors.notScenario';
      this.renderMain();
    }
  }

  // ---------- main area ----------

  private renderMain(): void {
    const main = this.host.querySelector<HTMLElement>('[data-lab-main]');
    if (!main) return;
    const exp = this.exp;
    const body = exp ? exp.body(this.stepMode ? this.step : null) : isTcpKind(this.kind) ? this.tcpBody() : this.arqBody();
    main.innerHTML = `
      <div class="lab-head">
        <span class="lab-badge" title="${escapeHtml(t('lab.simulationHint'))}">${escapeHtml(t('lab.simulation'))}</span>
        <strong>${escapeHtml(this.name || t(`lab.kinds.${this.kind}`))}</strong>
        ${this.canStep ? `<span class="lab-spacer"></span><button type="button" class="${this.stepMode ? '' : 'ghost'}" data-step-toggle aria-pressed="${this.stepMode}">${escapeHtml(t('lab.stepMode'))}</button>` : ''}
      </div>
      ${this.error ? `<p class="lab-error" role="alert">${escapeHtml(t(this.error))}</p>` : ''}
      ${this.stepMode && this.canStep ? this.stepPanel() : ''}
      <div class="lab-body">${body}</div>
      <p class="muted lab-note">${escapeHtml(t(exp ? `lab.modelNotes.${this.kind}` : 'lab.modelNote'))}</p>`;
    main.querySelector('[data-step-toggle]')?.addEventListener('click', () => {
      this.stepMode = !this.stepMode;
      this.step = 0;
      this.renderMain();
    });
    this.bindStepPanel(main);
    exp?.bindBody(main, (redraw) => { if (redraw) { this.renderSide(); this.renderMain(); } this.schedule(); });
  }

  private currentStep(): Step | undefined {
    return this.steps[this.step];
  }

  private stepPanel(): string {
    const s = this.currentStep();
    const total = this.steps.length;
    const text = s ? t(s.key, s.args) : t('lab.noSteps');
    const source = s?.source ? `<span class="lab-source">${escapeHtml(t(`lab.protocols.${s.source}`))}</span> ` : '';
    return `<div class="lab-steps">
      <div class="lab-step-bar">
        <button type="button" class="ghost" data-first title="${escapeHtml(t('lab.first'))}">«</button>
        <button type="button" class="ghost" data-prev title="${escapeHtml(t('lab.prev'))}">‹ ${escapeHtml(t('lab.prev'))}</button>
        <span class="lab-step-count">${total ? this.step + 1 : 0} / ${total}</span>
        <button type="button" class="ghost" data-next title="${escapeHtml(t('lab.next'))}">${escapeHtml(t('lab.next'))} ›</button>
        <button type="button" class="ghost" data-last title="${escapeHtml(t('lab.last'))}">»</button>
        <label class="lab-check"><input type="checkbox" data-important ${this.onlyImportant ? 'checked' : ''} /> ${escapeHtml(t('lab.onlyImportant'))}</label>
        <span class="muted lab-time">${s && !NO_TIME.includes(this.kind) ? escapeHtml(formatMs(s.timeMs)) : ''}</span>
      </div>
      <input type="range" class="lab-slider" data-slider min="0" max="${Math.max(0, total - 1)}" value="${this.step}" aria-label="${escapeHtml(t('lab.stepSlider'))}" />
      <p class="lab-step-text ${s?.important ? 'important' : ''}" aria-live="polite">${source}${escapeHtml(text)}</p>
    </div>`;
  }

  private bindStepPanel(main: HTMLElement): void {
    if (!this.stepMode || !this.canStep) return;
    const go = (index: number) => { this.step = clampStep(index, this.steps.length); this.renderMain(); };
    main.querySelector('[data-first]')?.addEventListener('click', () => go(0));
    main.querySelector('[data-prev]')?.addEventListener('click', () => go(this.step - 1));
    main.querySelector('[data-next]')?.addEventListener('click', () => go(this.step + 1));
    main.querySelector('[data-last]')?.addEventListener('click', () => go(this.steps.length - 1));
    main.querySelector<HTMLInputElement>('[data-slider]')?.addEventListener('input', (e) => go(Number((e.target as HTMLInputElement).value)));
    main.querySelector<HTMLInputElement>('[data-important]')?.addEventListener('change', (e) => {
      this.onlyImportant = (e.target as HTMLInputElement).checked;
      this.rebuildSteps();
      this.step = 0;
      this.renderMain();
    });
  }

  /** Time the diagrams stop at in step mode; null shows the whole run. */
  private cutoff(): number | null {
    return this.stepMode && this.canStep ? this.currentStep()?.timeMs ?? 0 : null;
  }

  // ---------- TCP (D1, D2) ----------

  private tcpBody(): string {
    if (!this.tcpResults.length) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const race = this.kind === 'race';
    return `${this.tcpChart(race)}${race ? this.legend() : this.phaseLegend()}${this.tcpStatsTable()}`;
  }

  private legend(): string {
    return `<div class="lab-legend">${this.tcpResults.map((r) => `<span><i style="background:${raceColors()[r.algorithm]}"></i>${escapeHtml(t(`lab.algorithms.${r.algorithm}`))}</span>`).join('')}</div>`;
  }

  private phaseLegend(): string {
    const th = theme();
    const swatch = (color: string, key: string) => `<span><i style="background:${color};opacity:.55"></i>${escapeHtml(t(`lab.phases.${key}`))}</span>`;
    return `<div class="lab-legend">${swatch(th.ack, 'slowStart')}${swatch(th.accent, 'congestionAvoidance')}${swatch(th.retrans, 'fastRecovery')}
      <span><i class="dash"></i>${escapeHtml(t('lab.ssthresh'))}</span></div>`;
  }

  private tcpChart(race: boolean): string {
    const th = theme();
    const W = 760, H = 340, L = 52, R = 14, T = 12, B = 34;
    const cut = this.cutoff();
    const results = this.tcpResults;
    const maxT = Math.max(1, ...results.map((r) => r.stats.durationMs || r.points.at(-1)?.timeMs || 1));
    const maxC = Math.max(2, ...results.map((r) => Math.max(...r.points.map((p) => Math.max(p.cwnd, race ? 0 : Math.min(p.ssthresh, r.stats.maxCwnd * 1.5))), 0)));
    const x = scale(0, maxT, L, W - R);
    const y = scale(0, maxC * 1.05, H - B, T);
    const parts: string[] = [];
    for (const v of niceTicks(maxC)) parts.push(`<line x1="${L}" x2="${W - R}" y1="${y(v)}" y2="${y(v)}" stroke="${th.border}" stroke-width="1" opacity=".6"/><text x="${L - 6}" y="${y(v) + 4}" text-anchor="end" fill="${th.muted}" font-size="11">${v}</text>`);
    for (const v of niceTicks(maxT)) parts.push(`<text x="${x(v)}" y="${H - B + 16}" text-anchor="middle" fill="${th.muted}" font-size="11">${escapeHtml(formatMs(v))}</text>`);
    parts.push(`<text x="14" y="${(T + H - B) / 2}" transform="rotate(-90 14 ${(T + H - B) / 2})" text-anchor="middle" fill="${th.muted}" font-size="11">${escapeHtml(t('lab.axisCwnd'))}</text>`);

    if (!race) {
      const r = results[0]!;
      const colors = { slowStart: th.ack, congestionAvoidance: th.accent, fastRecovery: th.retrans };
      for (let i = 0; i < r.points.length; i++) {
        const p = r.points[i]!;
        const next = r.points[i + 1]?.timeMs ?? maxT;
        parts.push(`<rect x="${x(p.timeMs)}" y="${T}" width="${Math.max(0.5, x(next) - x(p.timeMs))}" height="${H - B - T}" fill="${colors[p.phase]}" opacity=".13"/>`);
      }
      const ss = r.points.map((p, i) => `${i ? 'L' : 'M'}${x(p.timeMs).toFixed(1)},${y(Math.min(p.ssthresh, maxC * 1.05)).toFixed(1)}`).join(' ');
      parts.push(`<path d="${ss}" fill="none" stroke="${th.muted}" stroke-width="1.4" stroke-dasharray="5 4"/>`);
    }
    for (const r of results) {
      const color = race ? raceColors()[r.algorithm] : th.accent;
      const d = r.points.map((p, i) => `${i ? 'L' : 'M'}${x(p.timeMs).toFixed(1)},${y(p.cwnd).toFixed(1)}`).join(' ');
      parts.push(`<path d="${d}" fill="none" stroke="${color}" stroke-width="2"/>`);
    }
    if (cut !== null && !race) {
      const e = this.tcpResults[0]!.events.find((ev) => ev.timeMs === cut);
      parts.push(`<line x1="${x(cut)}" x2="${x(cut)}" y1="${T}" y2="${H - B}" stroke="${th.text}" stroke-width="1.5"/>`);
      if (e) parts.push(`<circle cx="${x(cut)}" cy="${y(e.cwnd)}" r="5" fill="${th.retrans}" stroke="${th.bg}" stroke-width="2"/>`);
    }
    return `<svg class="chart lab-chart" viewBox="0 0 ${W} ${H}" role="img" aria-label="${escapeHtml(t('lab.chartLabel'))}">${parts.join('')}</svg>`;
  }

  private tcpStatsTable(): string {
    const rows = this.tcpResults.map((r) => {
      const s = r.stats;
      return `<tr><td>${escapeHtml(t(`lab.algorithms.${r.algorithm}`))}</td><td class="num">${s.completed ? escapeHtml(formatMs(s.durationMs)) : escapeHtml(t('lab.notFinished'))}</td>
        <td class="num">${s.goodputMbps.toFixed(2)}</td><td class="num">${s.transmissions}</td><td class="num">${s.retransmissions}</td>
        <td class="num">${s.timeouts}</td><td class="num">${s.fastRetransmits}</td><td class="num">${s.queueDrops}</td><td class="num">${s.randomDrops}</td><td class="num">${s.maxCwnd.toFixed(1)}</td></tr>`;
    }).join('');
    const heads = ['algorithm', 'duration', 'goodput', 'transmissions', 'retransmissions', 'timeouts', 'fastRetransmits', 'queueDrops', 'randomDrops', 'maxCwnd'];
    return `<table class="an-table lab-table"><thead><tr>${heads.map((h) => `<th>${escapeHtml(t(`lab.stats.${h}`))}</th>`).join('')}</tr></thead><tbody>${rows}</tbody></table>
      ${this.tcpResults.some((r) => r.eventsTruncated) ? `<p class="muted">${escapeHtml(t('lab.truncated'))}</p>` : ''}`;
  }

  // ---------- ARQ (D3, D4) ----------

  private arqBody(): string {
    if (!this.arqResults.length) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const maxT = Math.max(1, ...this.arqResults.map((r) => Math.max(r.stats.durationMs, ...r.packets.map((p) => p.arriveMs ?? p.sentMs))));
    const diagrams = this.arqResults.map((r) => `<div class="lab-diagram"><h3>${escapeHtml(t(`lab.protocols.${r.protocol}`))}</h3>${this.sequenceDiagram(r, maxT)}</div>`).join('');
    return `<div class="lab-diagrams n${this.arqResults.length}">${diagrams}</div>${this.arqLegend()}${this.arqStatsTable()}`;
  }

  private arqLegend(): string {
    const th = theme();
    const sw = (color: string, key: string, dashed = false) => `<span><i style="background:${dashed ? 'transparent' : color};${dashed ? `border-top:2px dashed ${color};height:0` : ''}"></i>${escapeHtml(t(`lab.legend.${key}`))}</span>`;
    return `<div class="lab-legend">${sw(th.accent, 'data')}${sw(th.ack, 'ack')}${sw(th.retrans, 'retransmission')}${sw(th.rst, 'lost', true)}</div>`;
  }

  private sequenceDiagram(r: ArqResult, maxT: number): string {
    const th = theme();
    // Tall enough that packets sent TxMs apart stay readable (about 12 px each), within sensible limits.
    const W = 360, xs = 70, xr = W - 70, T = 34, B = 14;
    const H = Math.round(Math.min(1800, Math.max(460, T + B + (maxT / Math.max(0.1, r.params.txMs)) * 12)));
    const cut = this.cutoff();
    const y = scale(0, maxT, T, H - B);
    const labels = (H - T - B) * (r.params.txMs / maxT) >= 10;
    const parts: string[] = [];
    parts.push(`<text x="${xs}" y="16" text-anchor="middle" fill="${th.text}" font-size="12" font-weight="600">${escapeHtml(t('lab.sender'))}</text>`);
    parts.push(`<text x="${xr}" y="16" text-anchor="middle" fill="${th.text}" font-size="12" font-weight="600">${escapeHtml(t('lab.receiver'))}</text>`);
    parts.push(`<line x1="${xs}" x2="${xs}" y1="${T - 6}" y2="${H - B}" stroke="${th.muted}" stroke-width="1.5"/><line x1="${xr}" x2="${xr}" y1="${T - 6}" y2="${H - B}" stroke="${th.muted}" stroke-width="1.5"/>`);
    for (const p of r.packets) {
      const prog = cut === null ? { fraction: p.arriveMs === null ? LOST_FRACTION : 1, arrived: p.arriveMs !== null, lost: p.arriveMs === null } : packetProgress(p, cut);
      if (!prog) continue;
      const fromX = p.isAck ? xr : xs;
      const toX = p.isAck ? xs : xr;
      const y0 = y(p.sentMs);
      const y1 = p.arriveMs === null ? y(p.sentMs + (maxT * 0.06)) : y(p.arriveMs);
      const frac = prog.lost ? LOST_FRACTION : prog.fraction;
      const ex = fromX + (toX - fromX) * frac;
      const ey = y0 + (y1 - y0) * frac;
      const color = prog.lost ? th.rst : p.retransmission ? th.retrans : p.isAck ? th.ack : th.accent;
      parts.push(`<line x1="${fromX}" y1="${y0}" x2="${ex}" y2="${ey}" stroke="${color}" stroke-width="1.6" ${prog.lost ? 'stroke-dasharray="4 3"' : ''}/>`);
      if (prog.lost) parts.push(`<path d="M${ex - 4},${ey - 4} L${ex + 4},${ey + 4} M${ex + 4},${ey - 4} L${ex - 4},${ey + 4}" stroke="${th.rst}" stroke-width="2"/>`);
      else if (prog.arrived) parts.push(`<circle cx="${toX}" cy="${ey}" r="2.4" fill="${color}"/>`);
      if (labels) parts.push(`<text x="${(fromX + ex) / 2}" y="${(y0 + ey) / 2 - 3}" text-anchor="middle" fill="${color}" font-size="9">${escapeHtml(p.label)}</text>`);
    }
    if (cut !== null) parts.push(`<line x1="${xs - 30}" x2="${xr + 30}" y1="${y(cut)}" y2="${y(cut)}" stroke="${th.text}" stroke-width="1" stroke-dasharray="2 3" opacity=".7"/><text x="${W - 4}" y="${y(cut) - 3}" text-anchor="end" fill="${th.muted}" font-size="10">${escapeHtml(formatMs(cut))}</text>`);
    return `<svg class="chart lab-seq" viewBox="0 0 ${W} ${H}" role="img" aria-label="${escapeHtml(t('lab.diagramLabel', { protocol: t(`lab.protocols.${r.protocol}`) }))}">${parts.join('')}</svg>`;
  }

  private arqStatsTable(): string {
    const heads = ['protocol', 'duration', 'transmissions', 'retransmissions', 'unnecessary', 'dataLost', 'ackLost', 'timeouts', 'efficiency'];
    const rows = this.arqResults.map((r) => {
      const s = r.stats;
      return `<tr><td>${escapeHtml(t(`lab.protocols.${r.protocol}`))}</td><td class="num">${s.completed ? escapeHtml(formatMs(s.durationMs)) : escapeHtml(t('lab.notFinished'))}</td>
        <td class="num">${s.transmissions}</td><td class="num">${s.retransmissions}</td><td class="num">${s.unnecessaryRetransmissions}</td>
        <td class="num">${s.dataLost}</td><td class="num">${s.ackLost}</td><td class="num">${s.timeouts}</td><td class="num">${Math.round(s.efficiency * 100)} %</td></tr>`;
    }).join('');
    return `<table class="an-table lab-table"><thead><tr>${heads.map((h) => `<th>${escapeHtml(t(`lab.arqStats.${h}`))}</th>`).join('')}</tr></thead><tbody>${rows}</tbody></table>`;
  }
}
