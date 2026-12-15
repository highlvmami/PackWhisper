// Item 25: the TLS handshake and "what a cache does with a forged answer" experiments. Both are computed in the UI from the
// settings (see labProtocols.ts); they have no server part and no scenario file.
import { escapeHtml } from '../format';
import { t } from '../i18n';
import { simulateSpoofing, simulateTlsHandshake, type ProtoStep, type SpoofParams, type SpoofResult, type TlsParams, type TlsResult } from '../labProtocols';
import { formatMs } from '../labHelpers';
import type { Step } from '../labHelpers';
import type { LabKind, Scenario } from '../labTypes';
import type { Changed, Experiment } from './labExperiments';

const check = (group: string, key: string, value: boolean, disabled = false): string =>
  `<label class="lab-field lab-check-field"><span>${escapeHtml(t(`lab.fields.${group}.${key}`))}</span><input type="checkbox" data-check="${key}" ${value ? 'checked' : ''} ${disabled ? 'disabled' : ''} /></label>`;

const select = (group: string, key: string, value: string, options: string[]): string =>
  `<label class="lab-field"><span>${escapeHtml(t(`lab.fields.${group}.${key}`))}</span>
    <select data-select="${key}">${options.map((v) => `<option value="${v}" ${v === value ? 'selected' : ''}>${escapeHtml(t(`lab.${group}.opt_${v.replace('.', '_')}`))}</option>`).join('')}</select></label>`;

function bindSimple<T extends object>(side: HTMLElement, get: () => T, set: (next: T) => void, changed: Changed): void {
  side.querySelectorAll<HTMLInputElement>('input[data-check]').forEach((el) => el.addEventListener('change', () => { set({ ...get(), [el.dataset.check!]: el.checked }); changed(true); }));
  side.querySelectorAll<HTMLSelectElement>('select[data-select]').forEach((el) => el.addEventListener('change', () => { set({ ...get(), [el.dataset.select!]: el.value }); changed(true); }));
  side.querySelectorAll<HTMLInputElement>('input[data-number]').forEach((el) => el.addEventListener('input', () => {
    const v = Number(el.value);
    if (Number.isFinite(v)) { set({ ...get(), [el.dataset.number!]: Math.min(1000, Math.max(1, v)) }); changed(); }
  }));
}

const arrow = (from: ProtoStep['from']): string => (from === 'client' ? '→' : from === 'server' ? '←' : '•');

function stepRows(steps: readonly ProtoStep[], shown: number, current: number | null, showTime: boolean): string {
  return steps.slice(0, shown).map((s, i) => `<tr class="${i === current ? 'lab-current' : ''}">
    ${showTime ? `<td class="num">${escapeHtml(formatMs(s.timeMs))}</td>` : ''}<td class="lab-arrow" aria-hidden="true">${arrow(s.from)}</td>
    <td><span class="lab-tag ${s.from}">${escapeHtml(t(`lab.sides.${s.from}`))}</span></td><td>${escapeHtml(t(s.key, s.args))}${s.encrypted ? ` <span class="lab-tag enc">${escapeHtml(t('lab.tls.encrypted'))}</span>` : ''}</td></tr>`).join('');
}

abstract class LocalExperiment implements Experiment {
  abstract readonly kind: LabKind;
  protected importantOnly = true;
  abstract fields(): string;
  abstract bindFields(side: HTMLElement, changed: Changed): void;
  abstract run(): Promise<void>;
  protected abstract all(): ProtoStep[];
  protected abstract summary(): string;
  abstract ready(): boolean;

  steps(onlyImportant: boolean): Step[] {
    this.importantOnly = onlyImportant;
    return this.all().filter((s) => !onlyImportant || s.important).map((s) => ({ timeMs: s.timeMs, key: s.key, args: s.args, important: s.important }));
  }

  body(step: number | null): string {
    const list = this.all().filter((s) => step === null || !this.importantOnly || s.important);
    const shown = step === null ? list.length : step + 1;
    return `<table class="an-table lab-table"><tbody>${stepRows(list, shown, step, this.kind === 'tls')}</tbody></table>${this.summary()}`;
  }

  bindBody(): void { /* nothing interactive */ }
  reseed(): void { /* deterministic */ }
  collect(): Partial<Scenario> { return {}; }
  apply(): void { /* no scenario file for this experiment */ }
}

export class TlsExperiment extends LocalExperiment {
  readonly kind = 'tls' as const;
  private p: TlsParams = { version: '1.3', resumption: false, earlyData: false, clientCert: false, rttMs: 80 };
  private result: TlsResult | null = null;

  ready(): boolean { return this.result !== null; }

  fields(): string {
    return `${select('tls', 'version', this.p.version, ['1.2', '1.3'])}
      <label class="lab-field"><span>${escapeHtml(t('lab.fields.tls.rttMs'))}</span><input type="number" data-number="rttMs" min="1" max="1000" step="10" value="${this.p.rttMs}" /></label>
      ${check('tls', 'resumption', this.p.resumption)}${check('tls', 'earlyData', this.p.earlyData, !(this.p.version === '1.3' && this.p.resumption))}${check('tls', 'clientCert', this.p.clientCert)}`;
  }

  bindFields(side: HTMLElement, changed: Changed): void { bindSimple(side, () => this.p, (n) => { this.p = n; }, changed); }
  async run(): Promise<void> { this.result = simulateTlsHandshake(this.p); }
  protected all(): ProtoStep[] { return this.result?.steps ?? []; }

  protected summary(): string {
    const r = this.result;
    if (!r) return '';
    return `<p>${escapeHtml(t('lab.tls.summary', { trips: String(r.roundTrips), ms: formatMs(r.readyMs) }))}</p>
      ${r.earlyDataRisk ? `<p class="warn-note">${escapeHtml(t('lab.tls.earlyRisk'))}</p>` : ''}
      <p class="muted">${escapeHtml(t('lab.tls.note'))}</p>`;
  }
}

export class SpoofExperiment extends LocalExperiment {
  readonly kind = 'spoof' as const;
  private p: SpoofParams = { protocol: 'arp', staticEntry: false, ignoreUnsolicited: false, inspection: false, monitoring: true, dnssec: false, randomPort: false, encryptedDns: false };
  private result: SpoofResult | null = null;

  ready(): boolean { return this.result !== null; }

  fields(): string {
    const arp = this.p.protocol === 'arp';
    return `${select('spoof', 'protocol', this.p.protocol, ['arp', 'dns'])}
      ${arp ? `${check('spoof', 'staticEntry', this.p.staticEntry)}${check('spoof', 'ignoreUnsolicited', this.p.ignoreUnsolicited)}${check('spoof', 'inspection', this.p.inspection)}${check('spoof', 'monitoring', this.p.monitoring)}`
        : `${check('spoof', 'randomPort', this.p.randomPort)}${check('spoof', 'dnssec', this.p.dnssec)}${check('spoof', 'encryptedDns', this.p.encryptedDns)}`}`;
  }

  bindFields(side: HTMLElement, changed: Changed): void { bindSimple(side, () => this.p, (n) => { this.p = n; }, changed); }
  async run(): Promise<void> { this.result = simulateSpoofing(this.p); }
  protected all(): ProtoStep[] { return this.result?.steps ?? []; }

  protected summary(): string {
    const r = this.result;
    if (!r) return '';
    const by = r.stoppedBy ? t(`lab.spoof.by_${r.stoppedBy}`) : t('lab.spoof.byNothing');
    return `<p class="lab-verdict ${r.verdict}">${escapeHtml(t(`lab.spoof.verdict_${r.verdict}`, { by, odds: r.odds ?? '' }))}</p>
      <p class="muted">${escapeHtml(t(`lab.spoof.advice_${this.p.protocol}`))}</p><p class="muted">${escapeHtml(t('lab.spoof.note'))}</p>`;
  }
}
