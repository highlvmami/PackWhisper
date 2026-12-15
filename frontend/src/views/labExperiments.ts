// Laboratory II (K1-K6): routing, NAT, switch, shared medium access, DNS cache and HTTP race.
// Each experiment owns its parameters, calls its /api/sim endpoint and draws its own picture.
// Everything is a simulation computed from the parameters; no captured data is used.
import { escapeHtml } from '../format';
import { t } from '../i18n';
import { api } from '../api';
import {
  MAX_COST, addLink, addRouter, formatDnsQueries, linkKey, moveRouter, parseDnsQueries, removeLink, removeRouter, routeText,
  setCost, theoryPure, theorySlotted, validBreak,
} from '../labExtraHelpers';
import type { Topology } from '../labExtraHelpers';
import { formatMs, niceTicks, readField, scale, toPercent } from '../labHelpers';
import type { ParamSpec, Step } from '../labHelpers';
import type {
  DnsCacheParams, DnsCacheResult, HttpParams, HttpResult, MacParams, MacResult, NatParams, NatResult, RoutingParams, RoutingResult,
  SwitchParams, SwitchResult,
} from '../labExtraTypes';
import type { LabKind, Scenario } from '../labTypes';
import { SERIES_COLORS, theme } from './chartKit';
import { SpoofExperiment, TlsExperiment } from './labProtocolExperiments';

/** Called when a parameter changed: the run is repeated; `true` also redraws the form (e.g. a new router appears in a list). */
export type Changed = (redrawForm?: boolean) => void;

export interface Experiment {
  readonly kind: LabKind;
  /** Parameter form (inside the side panel). */
  fields(): string;
  bindFields(side: HTMLElement, changed: Changed): void;
  run(): Promise<void>;
  /** Steps for step mode; the index passed to `body` refers to this list. */
  steps(onlyImportant: boolean): Step[];
  /** Main area. `step` is the index in `steps()` (null shows the end of the run). */
  body(step: number | null): string;
  bindBody(main: HTMLElement, changed: Changed): void;
  reseed(seed: number): void;
  collect(): Partial<Scenario>;
  apply(scenario: Scenario): void;
  /** True once there is something to draw. */
  ready(): boolean;
}

// ----- form helpers -----

const num = (group: string, f: ParamSpec, value: number): string => {
  const shown = f.percent ? toPercent(value) : value;
  const hint = t(`lab.fieldHints.${group}.${f.key}`);
  return `<label class="lab-field" ${hint !== `lab.fieldHints.${group}.${f.key}` ? `title="${escapeHtml(hint)}"` : ''}><span>${escapeHtml(t(`lab.fields.${group}.${f.key}`))}</span>
    <input type="number" data-field="${f.key}" min="${f.min}" max="${f.max}" step="${f.step}" value="${shown}" /></label>`;
};

const check = (group: string, key: string, value: boolean): string =>
  `<label class="lab-field lab-check-field"><span>${escapeHtml(t(`lab.fields.${group}.${key}`))}</span><input type="checkbox" data-check="${key}" ${value ? 'checked' : ''} /></label>`;

const select = (group: string, key: string, value: string, options: [string, string][]): string =>
  `<label class="lab-field"><span>${escapeHtml(t(`lab.fields.${group}.${key}`))}</span>
    <select data-select="${key}">${options.map(([v, label]) => `<option value="${escapeHtml(v)}" ${v === value ? 'selected' : ''}>${escapeHtml(label)}</option>`).join('')}</select></label>`;

/** Wires number, checkbox and select fields of one group to an object. */
function bind<T extends object>(side: HTMLElement, specs: ParamSpec[], target: () => T, update: (patch: Partial<T>) => void, changed: Changed): void {
  side.querySelectorAll<HTMLInputElement>('input[data-field]').forEach((input) => {
    input.addEventListener('input', () => {
      const spec = specs.find((s) => s.key === input.dataset.field);
      if (!spec) return;
      const old = (target() as Record<string, number>)[spec.key] ?? 0;
      update({ [spec.key]: readField(input.value, spec, old) } as Partial<T>);
      changed();
    });
  });
  side.querySelectorAll<HTMLInputElement>('input[data-check]').forEach((input) => {
    input.addEventListener('change', () => { update({ [input.dataset.check!]: input.checked } as Partial<T>); changed(); });
  });
  side.querySelectorAll<HTMLSelectElement>('select[data-select]').forEach((sel) => {
    sel.addEventListener('change', () => { update({ [sel.dataset.select!]: sel.value } as Partial<T>); changed(); });
  });
}

const stepText = (key: string, args: Record<string, string>) => escapeHtml(t(key, args));

const badge = (cls: string, text: string) => `<span class="lab-tag ${cls}">${escapeHtml(text)}</span>`;

const svgText = (x: number, y: number, text: string, fill: string, size = 11, anchor = 'middle', extra = '') =>
  `<text x="${x}" y="${y}" text-anchor="${anchor}" fill="${fill}" font-size="${size}" ${extra}>${escapeHtml(text)}</text>`;

// ============================================================ K1 routing

const ROUTING_DEFAULT: RoutingParams = {
  nodes: [{ id: 'A', x: 120, y: 120 }, { id: 'B', x: 300, y: 120 }, { id: 'C', x: 480, y: 120 }, { id: 'D', x: 120, y: 280 }],
  links: [{ a: 'A', b: 'B', cost: 1 }, { a: 'B', b: 'C', cost: 1 }, { a: 'A', b: 'D', cost: 1 }],
  algorithm: 'distanceVector', source: 'A', breakA: null, breakB: null, poisonedReverse: false, maxRounds: 40,
};

type Tool = 'move' | 'router' | 'link';

export class RoutingExperiment implements Experiment {
  readonly kind = 'routing' as const;
  private p: RoutingParams = structuredClone(ROUTING_DEFAULT);
  private result: RoutingResult | null = null;
  private map: number[] = [];
  private tool: Tool = 'move';
  private selectedNode: string | null = null;
  private selectedLink: { a: string; b: string } | null = null;
  private pendingLinkFrom: string | null = null;

  ready(): boolean { return this.result !== null; }

  private topology(): Topology { return { nodes: this.p.nodes, links: this.p.links }; }

  private setTopology(top: Topology): void {
    this.p = { ...this.p, nodes: top.nodes, links: top.links };
    if (!top.nodes.some((n) => n.id === this.p.source)) this.p.source = top.nodes[0]!.id;
    [this.p.breakA, this.p.breakB] = validBreak(top, this.p.breakA, this.p.breakB);
    if (this.selectedNode && !top.nodes.some((n) => n.id === this.selectedNode)) this.selectedNode = null;
    if (this.selectedLink && !top.links.some((l) => linkKey(l) === linkKey(this.selectedLink!))) this.selectedLink = null;
  }

  fields(): string {
    const breakValue = this.p.breakA && this.p.breakB ? linkKey({ a: this.p.breakA, b: this.p.breakB }) : '';
    return `${select('routing', 'algorithm', this.p.algorithm, [['distanceVector', t('lab.routing.distanceVector')], ['linkState', t('lab.routing.linkState')]])}
      ${this.p.algorithm === 'linkState' ? select('routing', 'source', this.p.source, this.p.nodes.map((n): [string, string] => [n.id, n.id])) : check('routing', 'poisonedReverse', this.p.poisonedReverse)}
      ${select('routing', 'break', breakValue, [['', t('lab.routing.noBreak')], ...this.p.links.map((l): [string, string] => [linkKey(l), `${l.a} – ${l.b}`])])}
      <p class="muted lab-hint">${escapeHtml(t('lab.routing.editHint'))}</p>
      <div class="lab-buttons"><button type="button" class="ghost" data-reset-topology>${escapeHtml(t('lab.routing.reset'))}</button></div>`;
  }

  bindFields(side: HTMLElement, changed: Changed): void {
    side.querySelector<HTMLSelectElement>('[data-select="algorithm"]')?.addEventListener('change', (e) => {
      this.p.algorithm = (e.target as HTMLSelectElement).value as RoutingParams['algorithm'];
      changed(true);
    });
    side.querySelector<HTMLSelectElement>('[data-select="source"]')?.addEventListener('change', (e) => { this.p.source = (e.target as HTMLSelectElement).value; changed(); });
    side.querySelector<HTMLInputElement>('[data-check="poisonedReverse"]')?.addEventListener('change', (e) => { this.p.poisonedReverse = (e.target as HTMLInputElement).checked; changed(); });
    side.querySelector<HTMLSelectElement>('[data-select="break"]')?.addEventListener('change', (e) => {
      const v = (e.target as HTMLSelectElement).value;
      const link = this.p.links.find((l) => linkKey(l) === v);
      this.p.breakA = link?.a ?? null;
      this.p.breakB = link?.b ?? null;
      changed();
    });
    side.querySelector('[data-reset-topology]')?.addEventListener('click', () => { this.p = structuredClone(ROUTING_DEFAULT); this.selectedLink = null; this.selectedNode = null; changed(true); });
  }

  async run(): Promise<void> { this.result = await api.simRouting(this.p); }

  steps(onlyImportant: boolean): Step[] {
    this.map = [];
    const out: Step[] = [];
    (this.result?.steps ?? []).forEach((s, i) => {
      if (onlyImportant && !s.important) return;
      this.map.push(i);
      out.push({ timeMs: i, key: s.key, args: s.args, important: s.important });
    });
    return out;
  }

  body(step: number | null): string {
    const r = this.result;
    if (!r) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    this.currentIndex = step === null ? r.steps.length - 1 : this.map[step] ?? 0;
    const s = r.steps[this.currentIndex];
    if (!s) return '';
    const tools: Tool[] = ['move', 'router', 'link'];
    const edit = `<div class="lab-toolbar" role="toolbar" aria-label="${escapeHtml(t('lab.routing.tools'))}">
      ${tools.map((x) => `<button type="button" class="${x === this.tool ? '' : 'ghost'}" data-tool="${x}" aria-pressed="${x === this.tool}">${escapeHtml(t(`lab.routing.tool_${x}`))}</button>`).join('')}
      ${this.selectedLink ? `<label class="lab-inline">${escapeHtml(t('lab.routing.cost'))} <input type="number" min="1" max="${MAX_COST}" data-cost value="${this.p.links.find((l) => linkKey(l) === linkKey(this.selectedLink!))?.cost ?? 1}" /></label>` : ''}
      ${this.selectedNode || this.selectedLink ? `<button type="button" class="ghost" data-delete>${escapeHtml(t('lab.routing.delete'))}</button>` : ''}
    </div>`;
    const changes = s.changes.length
      ? `<ul class="lab-changes">${s.changes.slice(0, 12).map((c) => `<li>${escapeHtml(t('lab.routing.change', { router: c.router, dest: c.dest, old: c.oldCost >= 16 ? '∞' : String(c.oldCost), now: routeText(c.newCost, c.nextHop) }))}</li>`).join('')}${s.changes.length > 12 ? '<li>…</li>' : ''}</ul>` : '';
    return `${edit}<svg class="chart lab-graph" data-graph viewBox="0 0 640 360" role="img" aria-label="${escapeHtml(t('lab.routing.graphLabel'))}"></svg>
      ${changes}${this.tables(s)}
      <p class="muted">${escapeHtml(t('lab.routing.stats', { rounds: r.rounds, messages: r.messages }))}</p>`;
  }

  private tables(s: RoutingResult['steps'][number]): string {
    const infinity = 16;
    if (!s.tables.length) return '';
    if (this.p.algorithm === 'linkState') {
      const tb = s.tables[0]!;
      return `<table class="an-table lab-table"><caption>${escapeHtml(t('lab.routing.tableOf', { router: tb.router }))}</caption>
        <thead><tr><th>${escapeHtml(t('lab.routing.dest'))}</th><th>${escapeHtml(t('lab.routing.cost'))}</th><th>${escapeHtml(t('lab.routing.nextHop'))}</th><th></th></tr></thead>
        <tbody>${tb.entries.map((e) => `<tr><td>${escapeHtml(e.dest)}</td><td class="num">${e.cost >= infinity ? '∞' : e.cost}</td><td>${escapeHtml(e.nextHop && e.dest !== tb.router ? e.nextHop : '–')}</td><td>${e.settled ? '✓' : ''}</td></tr>`).join('')}</tbody></table>`;
    }
    const dests = s.tables[0]!.entries.map((e) => e.dest);
    const changed = new Set(s.changes.map((c) => `${c.router}>${c.dest}`));
    return `<table class="an-table lab-table"><caption>${escapeHtml(t('lab.routing.tables'))}</caption>
      <thead><tr><th>${escapeHtml(t('lab.routing.router'))}</th>${dests.map((d) => `<th>→ ${escapeHtml(d)}</th>`).join('')}</tr></thead>
      <tbody>${s.tables.map((tb) => `<tr><td><strong>${escapeHtml(tb.router)}</strong></td>${tb.entries.map((e) => `<td class="num ${changed.has(`${tb.router}>${e.dest}`) ? 'lab-changed' : ''}">${e.dest === tb.router ? '–' : escapeHtml(routeText(e.cost, e.nextHop, infinity))}</td>`).join('')}</tr>`).join('')}</tbody></table>`;
  }

  bindBody(main: HTMLElement, changed: Changed): void {
    const svg = main.querySelector<SVGSVGElement>('[data-graph]');
    if (!svg) return;
    const step = this.result?.steps[this.currentIndex ?? 0];
    const draw = () => this.drawGraph(svg, step);
    draw();

    main.querySelectorAll<HTMLButtonElement>('[data-tool]').forEach((b) => b.addEventListener('click', () => { this.tool = b.dataset.tool as Tool; this.pendingLinkFrom = null; changed(true); }));
    main.querySelector<HTMLInputElement>('[data-cost]')?.addEventListener('input', (e) => {
      if (!this.selectedLink) return;
      this.setTopology(setCost(this.topology(), this.selectedLink.a, this.selectedLink.b, Number((e.target as HTMLInputElement).value)));
      changed();
    });
    main.querySelector('[data-delete]')?.addEventListener('click', () => {
      if (this.selectedNode) this.setTopology(removeRouter(this.topology(), this.selectedNode));
      else if (this.selectedLink) this.setTopology(removeLink(this.topology(), this.selectedLink.a, this.selectedLink.b));
      this.selectedNode = null; this.selectedLink = null;
      changed(true);
    });

    const point = (e: PointerEvent) => {
      const m = svg.getScreenCTM()!.inverse();
      const p = svg.createSVGPoint(); p.x = e.clientX; p.y = e.clientY;
      const q = p.matrixTransform(m);
      return { x: Math.min(620, Math.max(20, q.x)), y: Math.min(340, Math.max(20, q.y)) };
    };
    let dragging: string | null = null;
    svg.addEventListener('pointerdown', (e) => {
      const nodeEl = (e.target as Element).closest<SVGElement>('[data-node]');
      const linkEl = (e.target as Element).closest<SVGElement>('[data-link]');
      if (nodeEl) {
        const id = nodeEl.dataset.node!;
        if (this.tool === 'link') {
          if (this.pendingLinkFrom && this.pendingLinkFrom !== id) {
            this.setTopology(addLink(this.topology(), this.pendingLinkFrom, id));
            this.pendingLinkFrom = null;
            changed(true);
          } else this.pendingLinkFrom = id;
          this.selectedNode = id; this.selectedLink = null; draw();
          return;
        }
        this.selectedNode = id; this.selectedLink = null;
        if (this.tool === 'move') { dragging = id; svg.setPointerCapture(e.pointerId); }
        draw();
      } else if (linkEl) {
        const [a, b] = linkEl.dataset.link!.split('-');
        this.selectedLink = { a: a!, b: b! }; this.selectedNode = null;
        changed(true);
      } else if (this.tool === 'router') {
        const q = point(e);
        this.setTopology(addRouter(this.topology(), q.x, q.y));
        changed(true);
      } else { this.selectedNode = null; this.selectedLink = null; this.pendingLinkFrom = null; changed(true); }
    });
    svg.addEventListener('pointermove', (e) => {
      if (!dragging) return;
      const q = point(e);
      this.setTopology(moveRouter(this.topology(), dragging, q.x, q.y));
      draw();
    });
    const end = () => { if (dragging) { dragging = null; changed(); } };
    svg.addEventListener('pointerup', end);
    svg.addEventListener('pointercancel', end);
  }

  /** Index into result.steps of the step on screen (set while drawing the body). */
  private currentIndex: number | null = null;

  private drawGraph(svg: SVGSVGElement, step: RoutingResult['steps'][number] | undefined): void {
    const th = theme();
    const nodes = new Map(this.p.nodes.map((n) => [n.id, n]));
    const highlight = new Set(step?.highlight ?? []);
    const brokenKey = this.p.breakA && this.p.breakB ? linkKey({ a: this.p.breakA, b: this.p.breakB }) : null;
    const showBroken = step?.linkBroken === true && brokenKey !== null;
    const parts: string[] = [];
    for (const l of this.p.links) {
      const a = nodes.get(l.a); const b = nodes.get(l.b);
      if (!a || !b) continue;
      const k = linkKey(l);
      const dead = showBroken && k === brokenKey;
      const sel = this.selectedLink && linkKey(this.selectedLink) === k;
      parts.push(`<g data-link="${k}" style="cursor:pointer"><line x1="${a.x}" y1="${a.y}" x2="${b.x}" y2="${b.y}" stroke="transparent" stroke-width="14"/>
        <line x1="${a.x}" y1="${a.y}" x2="${b.x}" y2="${b.y}" stroke="${dead ? th.rst : sel ? th.accent : th.muted}" stroke-width="${sel ? 3 : 2}" ${dead ? 'stroke-dasharray="6 5"' : ''}/>
        <rect x="${(a.x + b.x) / 2 - 11}" y="${(a.y + b.y) / 2 - 9}" width="22" height="18" rx="4" fill="${th.bg}" stroke="${th.border}"/>
        ${svgText((a.x + b.x) / 2, (a.y + b.y) / 2 + 4, String(l.cost), dead ? th.rst : th.text, 11)}</g>`);
      if (dead) parts.push(svgText((a.x + b.x) / 2, (a.y + b.y) / 2 - 16, '✕', th.rst, 15));
    }
    for (const n of this.p.nodes) {
      const lit = highlight.has(n.id);
      const sel = this.selectedNode === n.id || this.pendingLinkFrom === n.id;
      const isSource = this.p.algorithm === 'linkState' && n.id === this.p.source;
      parts.push(`<g data-node="${escapeHtml(n.id)}" style="cursor:${this.tool === 'move' ? 'grab' : 'pointer'}">
        <circle cx="${n.x}" cy="${n.y}" r="${lit ? 23 : 20}" fill="${th.panel}" stroke="${lit ? th.retrans : sel ? th.accent : isSource ? th.ack : th.border}" stroke-width="${lit || sel || isSource ? 3 : 2}"/>
        ${svgText(n.x, n.y + 4, n.id, th.text, 13, 'middle', 'font-weight="600" pointer-events="none"')}</g>`);
    }
    svg.innerHTML = parts.join('');
  }

  reseed(): void { /* routing has no randomness */ }

  collect(): Partial<Scenario> { return { routing: this.p }; }

  apply(s: Scenario): void { if (s.routing) { this.p = structuredClone(s.routing); this.selectedLink = null; this.selectedNode = null; } }
}

// ============================================================ K2 NAT

const NAT_SPECS: ParamSpec[] = [
  { key: 'hosts', min: 1, max: 8, step: 1 }, { key: 'flows', min: 1, max: 30, step: 1 }, { key: 'portStart', min: 1024, max: 60000, step: 100 },
  { key: 'idleTimeoutS', min: 5, max: 300, step: 5 }, { key: 'seed', min: 0, max: Number.MAX_SAFE_INTEGER, step: 1 },
];

export class NatExperiment implements Experiment {
  readonly kind = 'nat' as const;
  private p: NatParams = { hosts: 3, flows: 8, publicIp: '203.0.113.5', portStart: 50000, idleTimeoutS: 30, seed: 1 };
  private result: NatResult | null = null;

  ready(): boolean { return this.result !== null; }

  fields(): string {
    return `${NAT_SPECS.slice(0, 2).map((f) => num('nat', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}
      <label class="lab-field"><span>${escapeHtml(t('lab.fields.nat.publicIp'))}</span><input type="text" data-ip maxlength="15" value="${escapeHtml(this.p.publicIp)}" /></label>
      ${NAT_SPECS.slice(2).map((f) => num('nat', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}`;
  }

  bindFields(side: HTMLElement, changed: Changed): void {
    bind<NatParams>(side, NAT_SPECS, () => this.p, (patch) => { this.p = { ...this.p, ...patch }; }, changed);
    side.querySelector<HTMLInputElement>('[data-ip]')?.addEventListener('input', (e) => { this.p.publicIp = (e.target as HTMLInputElement).value; changed(); });
  }

  async run(): Promise<void> { this.result = await api.simNat(this.p); }

  steps(onlyImportant: boolean): Step[] {
    this.importantOnly = onlyImportant;
    return (this.result?.steps ?? []).filter((s) => !onlyImportant || s.important).map((s) => ({ timeMs: s.timeS * 1000, key: s.key, args: s.args, important: s.important }));
  }

  /** Steps the step mode walks through; the finished run always shows every step. */
  private visible(step: number | null): NatResult['steps'] {
    return (this.result?.steps ?? []).filter((s) => step === null || !this.importantOnly || s.important);
  }

  body(step: number | null): string {
    const r = this.result;
    if (!r) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const list = this.visible(step);
    const index = step === null ? list.length - 1 : step;
    const s = list[index];
    if (!s) return `<div class="empty">${escapeHtml(t('lab.noSteps'))}</div>`;
    const packet = s.packet
      ? `<div class="lab-packet ${s.packet.outcome}"><span>${escapeHtml(s.packet.source)}</span><b>→</b><span>${escapeHtml(s.packet.destination)}</span>
          ${s.packet.translatedSource ? `<div class="muted">${escapeHtml(t('lab.nat.nowSource'))} <code>${escapeHtml(s.packet.translatedSource)}</code></div>` : ''}
          ${s.packet.translatedDestination ? `<div class="muted">${escapeHtml(t('lab.nat.nowDestination'))} <code>${escapeHtml(s.packet.translatedDestination)}</code></div>` : ''}
          ${badge(s.packet.outcome, t(`lab.nat.outcome_${s.packet.outcome}`))}</div>` : '';
    const rows = s.table.map((e) => `<tr><td>${escapeHtml(`${e.internalIp}:${e.internalPort}`)}</td><td>${escapeHtml(`${r.params.publicIp}:${e.externalPort}`)}</td><td>${escapeHtml(e.remote)}</td><td class="num">${formatMs(Math.max(0, e.expiresS - s.timeS) * 1000)}</td></tr>`).join('');
    const log = list.slice(Math.max(0, index - 9), index + 1).reverse()
      .map((x, i) => `<li class="${i === 0 ? 'now' : ''}"><span class="muted">${x.timeS.toFixed(1)} s</span> ${stepText(x.key, x.args)}</li>`).join('');
    return `<div class="lab-nat-top"><div><h3>${escapeHtml(t('lab.nat.nowAt', { time: s.timeS.toFixed(1) }))}</h3>${packet}</div>
      <div class="lab-stats-box">${escapeHtml(t('lab.nat.stats', { ...r.stats }))}</div></div>
      <table class="an-table lab-table"><caption>${escapeHtml(t('lab.nat.table', { ip: r.params.publicIp }))}</caption>
        <thead><tr><th>${escapeHtml(t('lab.nat.internal'))}</th><th>${escapeHtml(t('lab.nat.external'))}</th><th>${escapeHtml(t('lab.nat.remote'))}</th><th>${escapeHtml(t('lab.nat.remaining'))}</th></tr></thead>
        <tbody>${rows || `<tr><td colspan="4" class="muted">${escapeHtml(t('lab.nat.empty'))}</td></tr>`}</tbody></table>
      <ul class="lab-log">${log}</ul>`;
  }

  private importantOnly = true;

  bindBody(): void { /* nothing interactive */ }

  reseed(seed: number): void { this.p = { ...this.p, seed }; }

  collect(): Partial<Scenario> { return { nat: this.p }; }

  apply(s: Scenario): void { if (s.nat) this.p = { ...s.nat }; }
}

// ============================================================ K3 switch

const SWITCH_SPECS: ParamSpec[] = [
  { key: 'ports', min: 3, max: 8, step: 1 }, { key: 'frames', min: 1, max: 60, step: 1 }, { key: 'agingS', min: 2, max: 600, step: 5 },
  { key: 'seed', min: 0, max: Number.MAX_SAFE_INTEGER, step: 1 },
];

export class SwitchExperiment implements Experiment {
  readonly kind = 'switch' as const;
  private p: SwitchParams = { ports: 5, frames: 14, agingS: 30, moveHost: true, seed: 1 };
  private result: SwitchResult | null = null;
  private importantOnly = true;

  ready(): boolean { return this.result !== null; }

  fields(): string {
    return `${SWITCH_SPECS.slice(0, 3).map((f) => num('switch', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}
      ${check('switch', 'moveHost', this.p.moveHost)}${num('switch', SWITCH_SPECS[3]!, this.p.seed)}`;
  }

  bindFields(side: HTMLElement, changed: Changed): void {
    bind<SwitchParams>(side, SWITCH_SPECS, () => this.p, (patch) => { this.p = { ...this.p, ...patch }; }, changed);
  }

  async run(): Promise<void> { this.result = await api.simSwitch(this.p); }

  private list(step: number | null): SwitchResult['steps'] { return (this.result?.steps ?? []).filter((s) => step === null || !this.importantOnly || s.important); }

  steps(onlyImportant: boolean): Step[] {
    this.importantOnly = onlyImportant;
    return (this.result?.steps ?? []).filter((s) => !onlyImportant || s.important).map((s) => ({ timeMs: s.timeS * 1000, key: s.key, args: s.args, important: s.important }));
  }

  body(step: number | null): string {
    const r = this.result;
    if (!r) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const list = this.list(step);
    const s = list[step === null ? list.length - 1 : step];
    if (!s) return `<div class="empty">${escapeHtml(t('lab.noSteps'))}</div>`;
    const th = theme();
    const ports = r.params.ports;
    const W = 640, H = 230, left = 60, right = W - 60;
    const x = scale(0, ports - 1, left, right);
    const learned = new Map(s.table.map((e) => [e.port + 1, e.mac]));
    const parts: string[] = [`<rect x="${left - 30}" y="70" width="${right - left + 60}" height="46" rx="8" fill="${th.panel}" stroke="${th.border}" stroke-width="2"/>`, svgText(W / 2, 98, t('lab.switch.device'), th.muted, 12)];
    for (let port = 1; port <= ports; port++) {
      const px = x(port - 1);
      const isIn = s.frame?.inPort === port;
      const isOut = s.outPorts.includes(port);
      const color = isIn ? th.accent : isOut ? th.ack : th.muted;
      parts.push(`<line x1="${px}" y1="116" x2="${px}" y2="170" stroke="${color}" stroke-width="${isIn || isOut ? 3 : 1.5}"/>`);
      parts.push(`<rect x="${px - 38}" y="170" width="76" height="40" rx="6" fill="${th.panel}" stroke="${color}" stroke-width="${isIn || isOut ? 2.5 : 1.5}"/>`);
      parts.push(svgText(px, 186, `${t('lab.switch.port')} ${port}`, th.text, 11));
      parts.push(svgText(px, 200, learned.get(port)?.slice(-5) ?? '?', th.muted, 10));
      if (isIn) parts.push(svgText(px, 60, '▼', th.accent, 16), svgText(px, 44, t('lab.switch.frameIn'), th.accent, 11));
      if (isOut) parts.push(svgText(px, 140, '▼', th.ack, 13));
    }
    const frameLine = s.frame ? `<p class="lab-frame"><code>${escapeHtml(s.frame.source)}</code> → <code>${escapeHtml(s.frame.destination)}</code> · ${escapeHtml(t('lab.switch.arrivedOn', { port: s.frame.inPort }))} ${badge(`act-${s.action}`, t(`lab.switch.action_${s.action}`))}</p>` : '';
    const rows = s.table.map((e) => `<tr><td><code>${escapeHtml(e.mac)}</code></td><td class="num">${e.port + 1}</td><td class="num">${formatMs(Math.max(0, e.expiresS - s.timeS) * 1000)}</td></tr>`).join('');
    return `${frameLine}<svg class="chart lab-switch" viewBox="0 0 ${W} ${H}" role="img" aria-label="${escapeHtml(t('lab.switch.label'))}">${parts.join('')}</svg>
      <table class="an-table lab-table"><caption>${escapeHtml(t('lab.switch.table'))}</caption>
        <thead><tr><th>MAC</th><th>${escapeHtml(t('lab.switch.port'))}</th><th>${escapeHtml(t('lab.nat.remaining'))}</th></tr></thead>
        <tbody>${rows || `<tr><td colspan="3" class="muted">${escapeHtml(t('lab.switch.empty'))}</td></tr>`}</tbody></table>
      <p class="muted">${escapeHtml(t('lab.switch.stats', { ...r.stats }))}</p>`;
  }

  bindBody(): void { /* nothing interactive */ }

  reseed(seed: number): void { this.p = { ...this.p, seed }; }

  collect(): Partial<Scenario> { return { switch: this.p }; }

  apply(s: Scenario): void { if (s.switch) this.p = { ...s.switch }; }
}

// ============================================================ K4 shared medium

const MAC_SPECS: ParamSpec[] = [
  { key: 'stations', min: 2, max: 30, step: 1 }, { key: 'load', min: 0.01, max: 5, step: 0.1 }, { key: 'frameTicks', min: 4, max: 50, step: 1 },
  { key: 'runTicks', min: 2000, max: 50000, step: 1000 }, { key: 'seed', min: 0, max: Number.MAX_SAFE_INTEGER, step: 1 },
];

export class MacExperiment implements Experiment {
  readonly kind = 'mac' as const;
  private p: MacParams = { protocol: 'pureAloha', stations: 10, load: 0.5, frameTicks: 10, runTicks: 20000, seed: 1 };
  private result: MacResult | null = null;
  private eventTimes: number[] = [];

  ready(): boolean { return this.result !== null; }

  fields(): string {
    return `${select('mac', 'protocol', this.p.protocol, [['pureAloha', t('lab.mac.pureAloha')], ['slottedAloha', t('lab.mac.slottedAloha')], ['csmaCd', t('lab.mac.csmaCd')]])}
      ${MAC_SPECS.map((f) => num('mac', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}`;
  }

  bindFields(side: HTMLElement, changed: Changed): void {
    bind<MacParams>(side, MAC_SPECS, () => this.p, (patch) => { this.p = { ...this.p, ...patch }; }, changed);
  }

  async run(): Promise<void> { this.result = await api.simMac(this.p); }

  steps(onlyImportant: boolean): Step[] {
    const events = (this.result?.events ?? []).filter((e) => !onlyImportant || e.important);
    this.eventTimes = events.map((e) => e.timeMs);
    return events.map((e) => ({ timeMs: e.timeMs, key: e.key, args: e.args, important: e.important }));
  }

  body(step: number | null): string {
    const r = this.result;
    if (!r) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const cut = step === null ? null : this.eventTimes[step] ?? 0;
    return `${this.traceChart(r, cut)}<div class="lab-legend"><span><i style="background:${theme().ack}"></i>${escapeHtml(t('lab.mac.success'))}</span>
      <span><i style="background:${theme().rst}"></i>${escapeHtml(t('lab.mac.collision'))}</span><span><i style="background:${theme().retrans}"></i>${escapeHtml(t('lab.mac.jam'))}</span></div>
      <p class="muted">${escapeHtml(t('lab.mac.stats', { protocol: t(`lab.mac.${r.params.protocol}`), throughput: (r.stats.throughput * 100).toFixed(1), successes: r.stats.successes, collisions: r.stats.collisions, attempts: r.stats.averageAttempts }))}</p>
      <h3>${escapeHtml(t('lab.mac.sweepTitle'))}</h3>${this.sweepChart(r)}`;
  }

  private traceChart(r: MacResult, cut: number | null): string {
    const th = theme();
    const rows = r.params.stations;
    const W = 760, left = 38, T = 8, rowH = Math.min(16, Math.max(9, 300 / rows)), H = T + rows * rowH + 28;
    const x = scale(0, 400, left, W - 10);
    const colors: Record<string, string> = { success: th.ack, collision: th.rst, jam: th.retrans };
    const parts: string[] = [];
    for (let i = 0; i < rows; i++) parts.push(svgText(left - 6, T + i * rowH + rowH * 0.72, `S${i + 1}`, th.muted, 9, 'end'));
    for (const v of niceTicks(400, 8)) parts.push(`<line x1="${x(v)}" x2="${x(v)}" y1="${T}" y2="${T + rows * rowH}" stroke="${th.border}" opacity=".5"/>`, svgText(x(v), H - 10, String(v), th.muted, 10));
    for (const s of r.trace) {
      if (cut !== null && s.startTick > cut) continue;
      const end = cut !== null ? Math.min(s.endTick, cut + 1) : s.endTick;
      parts.push(`<rect x="${x(s.startTick)}" y="${T + s.station * rowH + 1}" width="${Math.max(1.5, x(end) - x(s.startTick))}" height="${rowH - 2}" rx="2" fill="${colors[s.outcome] ?? th.muted}" opacity=".9"/>`);
    }
    if (cut !== null) parts.push(`<line x1="${x(cut)}" x2="${x(cut)}" y1="${T}" y2="${T + rows * rowH}" stroke="${th.text}" stroke-width="1.5"/>`);
    parts.push(svgText(W - 10, H - 10, t('lab.mac.ticks'), th.muted, 10, 'end'));
    return `<svg class="chart lab-chart" viewBox="0 0 ${W} ${H}" role="img" aria-label="${escapeHtml(t('lab.mac.traceLabel'))}">${parts.join('')}</svg>`;
  }

  private sweepChart(r: MacResult): string {
    const th = theme();
    const W = 760, H = 280, L = 48, R = 14, T = 12, B = 34;
    const maxG = 3;
    const x = scale(0, maxG, L, W - R);
    const y = scale(0, 1, H - B, T);
    const line = (pick: (p: MacResult['sweep'][number]) => number, color: string, dash = '') =>
      `<path d="${r.sweep.map((p, i) => `${i ? 'L' : 'M'}${x(p.load).toFixed(1)},${y(pick(p)).toFixed(1)}`).join(' ')}" fill="none" stroke="${color}" stroke-width="2.2" ${dash}/>`;
    const theory = (fn: (g: number) => number, color: string) => {
      const pts = Array.from({ length: 61 }, (_, i) => (i / 60) * maxG);
      return `<path d="${pts.map((g, i) => `${i ? 'L' : 'M'}${x(g).toFixed(1)},${y(fn(g)).toFixed(1)}`).join(' ')}" fill="none" stroke="${color}" stroke-width="1.2" stroke-dasharray="3 4" opacity=".7"/>`;
    };
    const parts: string[] = [];
    for (const v of [0, 0.25, 0.5, 0.75, 1]) parts.push(`<line x1="${L}" x2="${W - R}" y1="${y(v)}" y2="${y(v)}" stroke="${th.border}" opacity=".6"/>`, svgText(L - 6, y(v) + 4, v.toFixed(2), th.muted, 10, 'end'));
    for (const v of [0, 0.5, 1, 1.5, 2, 2.5, 3]) parts.push(svgText(x(v), H - B + 16, String(v), th.muted, 10));
    parts.push(svgText((L + W - R) / 2, H - 6, t('lab.mac.axisLoad'), th.muted, 11), svgText(12, (T + H - B) / 2, t('lab.mac.axisThroughput'), th.muted, 11, 'middle', `transform="rotate(-90 12 ${(T + H - B) / 2})"`));
    parts.push(theory(theoryPure, SERIES_COLORS[2]!), theory(theorySlotted, SERIES_COLORS[0]!));
    parts.push(line((p) => p.pureAloha, SERIES_COLORS[2]!), line((p) => p.slottedAloha, SERIES_COLORS[0]!), line((p) => p.csmaCd, SERIES_COLORS[1]!));
    parts.push(`<line x1="${x(Math.min(maxG, r.params.load))}" x2="${x(Math.min(maxG, r.params.load))}" y1="${T}" y2="${H - B}" stroke="${th.text}" stroke-dasharray="2 4" opacity=".6"/>`);
    const legend = [['pureAloha', SERIES_COLORS[2]!], ['slottedAloha', SERIES_COLORS[0]!], ['csmaCd', SERIES_COLORS[1]!]].map(([k, c]) => `<span><i style="background:${c}"></i>${escapeHtml(t(`lab.mac.${k}`))}</span>`).join('');
    return `<svg class="chart lab-chart" viewBox="0 0 ${W} ${H}" role="img" aria-label="${escapeHtml(t('lab.mac.sweepLabel'))}">${parts.join('')}</svg>
      <div class="lab-legend">${legend}<span class="muted">${escapeHtml(t('lab.mac.theory'))}</span></div>`;
  }

  bindBody(): void { /* nothing interactive */ }

  reseed(seed: number): void { this.p = { ...this.p, seed }; }

  collect(): Partial<Scenario> { return { mac: this.p }; }

  apply(s: Scenario): void { if (s.mac) this.p = { ...s.mac }; }
}

// ============================================================ K5 DNS cache

const DNS_SPECS: ParamSpec[] = [
  { key: 'clientRttMs', min: 1, max: 500, step: 1 }, { key: 'upstreamRttMs', min: 1, max: 2000, step: 5 },
  { key: 'ttlS', min: 1, max: 86400, step: 10 }, { key: 'delegationTtlS', min: 1, max: 604800, step: 60 },
];

export class DnsExperiment implements Experiment {
  readonly kind = 'dns' as const;
  private p: DnsCacheParams = {
    clientRttMs: 10, upstreamRttMs: 40, ttlS: 60, delegationTtlS: 3600,
    queries: [[0, 'www.example.com'], [5, 'www.example.com'], [12, 'mail.example.com'], [20, 'www.example.org'], [40, 'www.example.com'], [75, 'www.example.com'], [80, 'www.example.org'], [200, 'www.example.com']]
      .map(([atS, name]) => ({ atS: atS as number, name: name as string, ttlS: 0 })),
  };
  private result: DnsCacheResult | null = null;
  private queryText = formatDnsQueries(this.p.queries);
  private importantOnly = true;

  ready(): boolean { return this.result !== null; }

  fields(): string {
    return `${DNS_SPECS.map((f) => num('dns', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}
      <label class="lab-field lab-wide"><span>${escapeHtml(t('lab.fields.dns.queries'))}</span><textarea data-queries rows="9" spellcheck="false">${escapeHtml(this.queryText)}</textarea></label>
      <p class="muted lab-hint">${escapeHtml(t('lab.fieldHints.dns.queries'))}</p>`;
  }

  bindFields(side: HTMLElement, changed: Changed): void {
    bind<DnsCacheParams>(side, DNS_SPECS, () => this.p, (patch) => { this.p = { ...this.p, ...patch }; }, changed);
    side.querySelector<HTMLTextAreaElement>('[data-queries]')?.addEventListener('input', (e) => {
      this.queryText = (e.target as HTMLTextAreaElement).value;
      this.p = { ...this.p, queries: parseDnsQueries(this.queryText) };
      changed();
    });
  }

  async run(): Promise<void> { this.result = await api.simDns(this.p); }

  private list(step: number | null): DnsCacheResult['steps'] { return (this.result?.steps ?? []).filter((s) => step === null || !this.importantOnly || s.important); }

  steps(onlyImportant: boolean): Step[] {
    this.importantOnly = onlyImportant;
    return (this.result?.steps ?? []).filter((s) => !onlyImportant || s.important).map((s) => ({ timeMs: s.atS * 1000, key: s.key, args: s.args, important: s.important }));
  }

  body(step: number | null): string {
    const r = this.result;
    if (!r) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const list = this.list(step);
    const index = step === null ? list.length - 1 : step;
    const shown = list.slice(0, index + 1);
    const current = list[index];
    const maxMs = Math.max(1, ...r.steps.map((s) => s.latencyMs));
    const rows = shown.map((s, i) => `<tr class="${i === index && step !== null ? 'lab-current' : ''}"><td class="num">${s.atS}</td><td>${escapeHtml(s.name)}</td>
      <td>${badge(`dns-${s.kind}`, t(`lab.dns.kind_${s.kind}`))}</td><td>${s.path.length ? escapeHtml(s.path.map((p) => t(`lab.dns.hop_${p}`)).join(' → ')) : '–'}</td>
      <td class="num">${formatMs(s.latencyMs)}</td><td><span class="lab-bar ${s.kind}" style="width:${Math.max(2, (s.latencyMs / maxMs) * 100)}%"></span></td></tr>`).join('');
    const cache = current ? current.cache.map((e) => `<tr><td>${badge(`dns-c-${e.kind}`, t(`lab.dns.cache_${e.kind}`))}</td><td>${escapeHtml(e.name)}</td><td class="num">${formatMs(Math.max(0, e.remainingS) * 1000)}</td></tr>`).join('') : '';
    return `<table class="an-table lab-table"><thead><tr><th>${escapeHtml(t('lab.dns.at'))}</th><th>${escapeHtml(t('lab.dns.name'))}</th><th></th><th>${escapeHtml(t('lab.dns.path'))}</th><th>${escapeHtml(t('lab.dns.latency'))}</th><th></th></tr></thead><tbody>${rows}</tbody></table>
      <table class="an-table lab-table"><caption>${escapeHtml(t('lab.dns.cacheNow'))}</caption><tbody>${cache || `<tr><td class="muted">${escapeHtml(t('lab.dns.cacheEmpty'))}</td></tr>`}</tbody></table>
      <p class="muted">${escapeHtml(t('lab.dns.stats', { hits: r.stats.hits, misses: r.stats.misses, hitMs: r.stats.averageHitMs, missMs: r.stats.averageMissMs }))}</p>`;
  }

  bindBody(): void { /* nothing interactive */ }

  reseed(): void { /* DNS has no randomness */ }

  collect(): Partial<Scenario> { return { dns: this.p }; }

  apply(s: Scenario): void {
    if (!s.dns) return;
    this.p = structuredClone(s.dns);
    this.queryText = formatDnsQueries(this.p.queries);
  }
}

// ============================================================ K6 HTTP race

const HTTP_SPECS: ParamSpec[] = [
  { key: 'resources', min: 1, max: 80, step: 1 }, { key: 'htmlKb', min: 1, max: 2000, step: 5 }, { key: 'averageKb', min: 1, max: 2000, step: 5 },
  { key: 'rttMs', min: 1, max: 1000, step: 10 }, { key: 'bandwidthMbps', min: 0.5, max: 1000, step: 5 }, { key: 'lossRate', min: 0, max: 20, step: 0.5, percent: true },
  { key: 'http11Connections', min: 1, max: 12, step: 1 }, { key: 'seed', min: 0, max: Number.MAX_SAFE_INTEGER, step: 1 },
];

export class HttpExperiment implements Experiment {
  readonly kind = 'http' as const;
  private p: HttpParams = { resources: 20, htmlKb: 30, averageKb: 60, rttMs: 60, bandwidthMbps: 20, lossRate: 0.01, tls12: false, zeroRtt: false, http11Connections: 6, seed: 1 };
  private results: HttpResult[] = [];
  private eventTimes: number[] = [];

  ready(): boolean { return this.results.length > 0; }

  fields(): string {
    return `${HTTP_SPECS.slice(0, 6).map((f) => num('http', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}
      ${check('http', 'tls12', this.p.tls12)}${check('http', 'zeroRtt', this.p.zeroRtt)}
      ${HTTP_SPECS.slice(6).map((f) => num('http', f, (this.p as unknown as Record<string, number>)[f.key]!)).join('')}`;
  }

  bindFields(side: HTMLElement, changed: Changed): void {
    bind<HttpParams>(side, HTTP_SPECS, () => this.p, (patch) => { this.p = { ...this.p, ...patch }; }, changed);
  }

  async run(): Promise<void> { this.results = await api.simHttp(this.p); }

  steps(onlyImportant: boolean): Step[] {
    const all = this.results.flatMap((r) => r.events.map((e, i) => ({ r, e, i })).filter((x) => !onlyImportant || x.e.important));
    const sorted = all.map((x, n) => ({ ...x, n })).sort((a, b) => a.e.timeMs - b.e.timeMs || a.n - b.n);
    this.eventTimes = sorted.map((x) => x.e.timeMs);
    return sorted.map((x) => ({ timeMs: x.e.timeMs, key: x.e.key, args: x.e.args, important: x.e.important, source: x.r.version }));
  }

  body(step: number | null): string {
    if (!this.results.length) return `<div class="empty">${escapeHtml(t('lab.running'))}</div>`;
    const cut = step === null ? null : this.eventTimes[step] ?? 0;
    const maxMs = Math.max(1, ...this.results.map((r) => r.stats.loadMs));
    const heads = ['protocol', 'load', 'setup', 'connections', 'stalls', 'stallMs'];
    const rows = this.results.map((r) => `<tr><td>${escapeHtml(t(`lab.protocols.${r.version}`))}</td><td class="num">${r.stats.completed ? formatMs(r.stats.loadMs) : escapeHtml(t('lab.notFinished'))}</td><td class="num">${formatMs(r.stats.setupMs)}</td>
      <td class="num">${r.stats.connections}</td><td class="num">${r.stats.stalls}</td><td class="num">${formatMs(r.stats.stallMs)}</td></tr>`).join('');
    const legend = `<div class="lab-legend"><span><i style="background:${theme().muted}"></i>${escapeHtml(t('lab.http.setupBar'))}</span><span><i style="background:${theme().border}"></i>${escapeHtml(t('lab.http.waitBar'))}</span>
      <span><i style="background:${SERIES_COLORS[0]}"></i>${escapeHtml(t('lab.http.transferBar'))}</span><span><i style="background:${theme().rst}"></i>${escapeHtml(t('lab.http.stallMark'))}</span></div>`;
    return `<div class="lab-diagrams n3">${this.results.map((r) => `<div class="lab-diagram"><h3>${escapeHtml(t(`lab.protocols.${r.version}`))} · ${r.stats.completed ? formatMs(r.stats.loadMs) : '…'}</h3>${this.gantt(r, maxMs, cut)}</div>`).join('')}</div>${legend}
      <table class="an-table lab-table"><thead><tr>${heads.map((h) => `<th>${escapeHtml(t(`lab.http.stats_${h}`))}</th>`).join('')}</tr></thead><tbody>${rows}</tbody></table>
      <p class="muted">${escapeHtml(t('lab.http.note'))}</p>`;
  }

  private gantt(r: HttpResult, maxMs: number, cut: number | null): string {
    const th = theme();
    const W = 300, L = 4, rowH = 7, T = 14, rows = r.transfers.length;
    const H = T + (rows + 1) * rowH + 18;
    const x = scale(0, maxMs, L, W - 4);
    const parts: string[] = [];
    const clip = (v: number) => (cut === null ? v : Math.min(v, cut));
    parts.push(`<rect x="${x(0)}" y="${T}" width="${Math.max(0.5, x(clip(r.stats.setupMs)) - x(0))}" height="${rowH - 1}" fill="${th.muted}"/>`);
    r.transfers.forEach((tr, i) => {
      const y = T + (i + 1) * rowH;
      if (cut !== null && tr.requestMs > cut) return;
      parts.push(`<rect x="${x(tr.requestMs)}" y="${y}" width="${Math.max(0.5, x(clip(tr.startMs)) - x(tr.requestMs))}" height="${rowH - 1}" fill="${th.border}"/>`);
      if (cut === null || tr.startMs < cut) parts.push(`<rect x="${x(tr.startMs)}" y="${y}" width="${Math.max(0.5, x(clip(tr.endMs)) - x(tr.startMs))}" height="${rowH - 1}" fill="${SERIES_COLORS[(tr.connection - 1) % SERIES_COLORS.length]}"/>`);
    });
    for (const e of r.events) {
      if (!e.key.startsWith('sim.http.stall') || (cut !== null && e.timeMs > cut)) continue;
      const idx = r.transfers.findIndex((tr) => tr.name === e.args.name);
      if (idx >= 0) parts.push(`<rect x="${x(e.timeMs) - 1}" y="${T + (idx + 1) * rowH - 1}" width="2.5" height="${rowH + 1}" fill="${th.rst}"/>`);
    }
    for (const v of niceTicks(maxMs, 4)) parts.push(`<line x1="${x(v)}" x2="${x(v)}" y1="${T - 3}" y2="${T + (rows + 1) * rowH}" stroke="${th.border}" opacity=".5"/>`, svgText(x(v), H - 4, formatMs(v), th.muted, 8));
    if (cut !== null) parts.push(`<line x1="${x(cut)}" x2="${x(cut)}" y1="${T - 3}" y2="${T + (rows + 1) * rowH}" stroke="${th.text}" stroke-width="1.2"/>`);
    return `<svg class="chart lab-gantt" viewBox="0 0 ${W} ${H}" role="img" aria-label="${escapeHtml(t('lab.http.ganttLabel', { protocol: t(`lab.protocols.${r.version}`) }))}">${parts.join('')}</svg>`;
  }

  bindBody(): void { /* nothing interactive */ }

  reseed(seed: number): void { this.p = { ...this.p, seed }; }

  collect(): Partial<Scenario> { return { http: this.p }; }

  apply(s: Scenario): void { if (s.http) this.p = { ...s.http }; }
}

export function createExperiments(): Record<string, Experiment> {
  return {
    routing: new RoutingExperiment(), nat: new NatExperiment(), switch: new SwitchExperiment(),
    mac: new MacExperiment(), dns: new DnsExperiment(), http: new HttpExperiment(),
    tls: new TlsExperiment(), spoof: new SpoofExperiment(),
  };
}
