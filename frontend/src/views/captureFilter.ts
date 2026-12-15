// A4 — capture filter (BPF) next to the interface picker. Unlike the display filter (G1),
// what it filters out is never captured, so it is checked before capture starts and
// locked while capturing.
import { api } from '../api';
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { previewCaptureFilter } from '../bpfPreview';
import { formatNumber } from '../format';
import type { AppSocketsInfo, CaptureFilterPreset, PacketRow, SavedFilter } from '../types';
import { askFilterName, openBpfBuilder, openSavedFilters, withSavedFilter } from './filterDialogs';

const APP_OPTION = '__app__';
const BUILDER_OPTION = '__builder__';
const SAVE_OPTION = '__save__';
const MANAGE_OPTION = '__manage__';

export class CaptureFilterBox {
  private presets: CaptureFilterPreset[] = [];
  private appsSupported = false;
  private valid: boolean | null = true;
  private checkTimer: number | undefined;
  private readonly input: HTMLInputElement;
  private readonly select: HTMLSelectElement;
  private readonly preview: HTMLElement;
  /** Packets already in memory, used for the preview. */
  rows: () => readonly PacketRow[] = () => [];
  /** Saved filters (item 20); the owner stores them in the settings. */
  saved: () => readonly SavedFilter[] = () => [];
  onSavedChange: (next: SavedFilter[]) => void = () => undefined;

  constructor(host: HTMLElement, private readonly dialog: HTMLDialogElement, private readonly onError: (text: string) => void) {
    host.classList.add('capture-filter');
    host.innerHTML = `<input data-cf spellcheck="false" autocomplete="off" /><select data-cf-presets></select><span class="cf-preview muted" data-cf-preview aria-live="polite"></span>`;
    this.preview = host.querySelector('[data-cf-preview]')!;
    this.input = host.querySelector('[data-cf]')!;
    this.select = host.querySelector('[data-cf-presets]')!;
    this.input.addEventListener('input', () => {
      clearTimeout(this.checkTimer);
      this.checkTimer = window.setTimeout(() => void this.check(), 400);
    });
    this.select.addEventListener('change', () => {
      const value = this.select.value;
      this.select.value = '';
      if (value === APP_OPTION) void this.pickApp();
      else if (value === BUILDER_OPTION) void openBpfBuilder(this.dialog).then((x) => { if (x) this.set(x); });
      else if (value === SAVE_OPTION) void this.saveCurrent();
      else if (value === MANAGE_OPTION) openSavedFilters(this.dialog, [...this.saved()], 'capture', (n) => { this.onSavedChange(n); this.retranslate(); }, (x) => this.set(x));
      else if (value) this.set(value);
    });
    void api.captureFilters().then((f) => {
      this.presets = f.presets;
      this.appsSupported = f.appsSupported;
      this.retranslate();
    }).catch(() => undefined);
    this.retranslate();
  }

  get value(): string | null {
    const v = this.input.value.trim();
    return v ? v : null;
  }

  set(value: string | null): void {
    this.input.value = value ?? '';
    void this.check();
  }

  setLocked(locked: boolean): void {
    this.input.disabled = locked;
    this.select.disabled = locked;
  }

  retranslate(): void {
    this.input.placeholder = t('captureFilter.placeholder');
    this.input.title = t('captureFilter.help');
    this.select.innerHTML = `<option value="">${escapeHtml(t('captureFilter.presets'))}</option>`
      + this.presets.map((p) => `<option value="${escapeHtml(p.expression)}">${escapeHtml(t(`captureFilter.preset.${p.id}`))} — ${escapeHtml(p.expression)}</option>`).join('')
      + this.saved().filter((f) => f.kind === 'capture').map((f) => `<option value="${escapeHtml(f.expression)}">${escapeHtml(f.name)} — ${escapeHtml(f.expression)}</option>`).join('')
      + `<option value="${BUILDER_OPTION}">${escapeHtml(t('savedFilters.builder'))}</option><option value="${SAVE_OPTION}">${escapeHtml(t('savedFilters.saveCurrent'))}</option><option value="${MANAGE_OPTION}">${escapeHtml(t('savedFilters.manage'))}</option>`
      + (this.appsSupported ? `<option value="${APP_OPTION}">${escapeHtml(t('captureFilter.preset.app'))}</option>` : '');
  }

  private async saveCurrent(): Promise<void> {
    const value = this.value;
    if (!value) { this.onError(t('savedFilters.empty')); return; }
    const name = await askFilterName(this.dialog, value);
    if (!name) return;
    this.onSavedChange(withSavedFilter(this.saved(), { name, expression: value, kind: 'capture' }));
    this.retranslate();
  }

  /** Validates before starting; returns false (and explains) when the expression is wrong. */
  async ensureValid(): Promise<boolean> {
    await this.check();
    return this.valid !== false;
  }

  private async check(): Promise<void> {
    const value = this.value;
    if (!value) { this.show(true, null); return; }
    try {
      const result = await api.checkCaptureFilter(value);
      if (this.value !== value) return;
      this.show(result.valid, result.error);
    } catch {
      this.show(null, null);
    }
  }

  private show(valid: boolean | null, error: string | null): void {
    this.valid = valid;
    this.input.classList.toggle('invalid', valid === false);
    this.input.classList.toggle('active', valid !== false && !!this.value);
    this.showPreview(valid);
    this.input.title = valid === false ? `${t('captureFilter.invalid', { detail: error ?? '' })}\n${t('captureFilter.help')}` : t('captureFilter.help');
  }

  /** Says how many packets in memory the filter would have kept ("what if" before the next capture). */
  private showPreview(valid: boolean | null): void {
    const value = this.value;
    const rows = this.rows();
    if (!value || valid === false || rows.length === 0) { this.preview.textContent = ''; return; }
    const result = previewCaptureFilter(value, rows);
    this.preview.textContent = result
      ? t('captureFilter.preview', { matched: formatNumber(result.matched), total: formatNumber(result.total), percent: formatNumber(result.total ? result.matched * 100 / result.total : 0, 1) })
      : t('captureFilter.noPreview');
  }

  /** "Sadece bu uygulama": list apps with open sockets, build a BPF from their ports. */
  private async pickApp(): Promise<void> {
    let apps: AppSocketsInfo[] = [];
    try { apps = await api.apps(); } catch { /* shown as empty */ }
    this.dialog.innerHTML = `
      <form method="dialog" class="app-picker">
        <h2>${escapeHtml(t('captureFilter.appTitle'))}</h2>
        <p class="muted">${escapeHtml(t('captureFilter.appHelp'))}</p>
        ${apps.length === 0 ? `<p>${escapeHtml(t('captureFilter.appNone'))}</p>` : `<ul>${apps.map((a) => `<li><button type="button" class="ghost" data-app="${escapeHtml(a.name)}">${escapeHtml(a.name)}
          <span class="muted">${escapeHtml(t('captureFilter.appPorts', { tcp: a.tcp, udp: a.udp }))}</span></button></li>`).join('')}</ul>`}
        <div class="dialog-actions"><button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button></div>
      </form>`;
    this.dialog.querySelectorAll<HTMLButtonElement>('[data-app]').forEach((b) => {
      b.onclick = async () => {
        try {
          const result = await api.appCaptureFilter(b.dataset.app!);
          this.set(result.expression);
          this.dialog.close();
        } catch {
          this.onError(t('errors.filter.appNoPorts'));
        }
      };
    });
    if (!this.dialog.open) this.dialog.showModal();
  }
}
