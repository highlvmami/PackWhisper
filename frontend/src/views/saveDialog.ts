// A3 + G4 — "Kaydet" dialog: export packets as pcap/pcapng (all, the ones matching the
// display filter, or one connection) or save the whole session with bookmarks (.pwsession).
// Section 2: both files contain full packet contents, so the warning is always shown.
import { t } from '../i18n';
import { escapeHtml, formatNumber } from '../format';
import type { AnonymizePreview } from '../api';

export type ExportScope = 'all' | 'filtered' | 'connection';

export interface AnonymizeChoices { removePayload: boolean; scrubDnsNames: boolean; normalizeTime: boolean }

export interface SaveDialogOptions {
  packets: number;
  filteredCount: number | null;
  connectionName: string | null;
  bookmarks: number;
  exportPackets: (format: 'pcapng' | 'pcap', scope: ExportScope) => Promise<void>;
  saveSession: () => Promise<void>;
  previewAnonymized: (choices: AnonymizeChoices, scope: ExportScope) => Promise<AnonymizePreview>;
  exportAnonymized: (choices: AnonymizeChoices, scope: ExportScope) => Promise<void>;
  exportTable: (format: 'csv' | 'json', scope: ExportScope) => Promise<void>;
}

export function openSaveDialog(dialog: HTMLDialogElement, o: SaveDialogOptions): void {
  const scopes: { id: ExportScope; label: string; disabled: boolean }[] = [
    { id: 'all', label: t('save.scope.all', { count: formatNumber(o.packets) }), disabled: o.packets === 0 },
    { id: 'filtered', label: o.filteredCount === null ? t('save.scope.filteredNone') : t('save.scope.filtered', { count: formatNumber(o.filteredCount) }), disabled: !o.filteredCount },
    { id: 'connection', label: o.connectionName ? t('save.scope.connection', { name: o.connectionName }) : t('save.scope.connectionNone'), disabled: !o.connectionName },
  ];
  dialog.innerHTML = `
    <form method="dialog" class="save-dialog">
      <h2>${escapeHtml(t('save.title'))}</h2>
      <p class="privacy-warning" role="alert">⚠ ${escapeHtml(t('save.warning'))}</p>
      <section>
        <h3>${escapeHtml(t('save.sessionTitle'))}</h3>
        <p class="muted">${escapeHtml(t('save.sessionHelp', { bookmarks: o.bookmarks }))}</p>
        <button type="button" data-session ${o.packets === 0 ? 'disabled' : ''}>${escapeHtml(t('save.sessionButton'))}</button>
      </section>
      <section>
        <h3>${escapeHtml(t('save.exportTitle'))}</h3>
        <fieldset>
          ${scopes.map((s, i) => `<label class="check"><input type="radio" name="scope" value="${s.id}" ${s.disabled ? 'disabled' : ''} ${i === 0 && !s.disabled ? 'checked' : ''} /> ${escapeHtml(s.label)}</label>`).join('')}
        </fieldset>
        <label>${escapeHtml(t('save.format'))}
          <select name="format">
            <option value="pcapng">pcapng — ${escapeHtml(t('save.pcapng'))}</option>
            <option value="pcap">pcap — ${escapeHtml(t('save.pcap'))}</option>
          </select>
        </label>
        <button type="button" data-export ${o.packets === 0 ? 'disabled' : ''}>${escapeHtml(t('save.exportButton'))}</button>
      </section>
      <section>
        <h3>${escapeHtml(t('save.table.title'))}</h3>
        <p class="muted">${escapeHtml(t('save.table.help'))}</p>
        <div class="row">
          <select name="tableFormat"><option value="csv">CSV</option><option value="json">JSON</option></select>
          <button type="button" data-table ${o.packets === 0 ? 'disabled' : ''}>${escapeHtml(t('save.table.button'))}</button>
        </div>
      </section>
      <section>
        <h3>${escapeHtml(t('save.anon.title'))}</h3>
        <p class="muted">${escapeHtml(t('save.anon.help'))}</p>
        <label class="check"><input type="checkbox" name="anonPayload" checked /> ${escapeHtml(t('save.anon.payload'))}</label>
        <label class="check"><input type="checkbox" name="anonDns" checked /> ${escapeHtml(t('save.anon.dns'))}</label>
        <label class="check"><input type="checkbox" name="anonTime" checked /> ${escapeHtml(t('save.anon.time'))}</label>
        <div class="anon-preview" data-anon-preview aria-live="polite"></div>
        <div class="row">
          <button type="button" data-anon-preview-btn ${o.packets === 0 ? 'disabled' : ''}>${escapeHtml(t('save.anon.preview'))}</button>
          <button type="button" data-anon-export ${o.packets === 0 ? 'disabled' : ''}>${escapeHtml(t('save.anon.export'))}</button>
        </div>
      </section>
      <p class="muted" data-save-status></p>
      <div class="dialog-actions"><button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button></div>
    </form>`;

  const form = dialog.querySelector('form')!;
  const status = form.querySelector<HTMLElement>('[data-save-status]')!;
  const busy = async (work: () => Promise<void>) => {
    form.querySelectorAll('button').forEach((b) => { b.disabled = true; });
    status.textContent = t('save.working');
    try {
      await work();
      dialog.close();
    } catch {
      status.textContent = '';
      form.querySelectorAll('button').forEach((b) => { b.disabled = false; });
    }
  };
  form.querySelector<HTMLButtonElement>('[data-session]')!.onclick = () => void busy(o.saveSession);
  form.querySelector<HTMLButtonElement>('[data-export]')!.onclick = () => {
    const scope = (form.querySelector<HTMLInputElement>('input[name=scope]:checked')?.value ?? 'all') as ExportScope;
    const format = (form.elements.namedItem('format') as HTMLSelectElement).value as 'pcapng' | 'pcap';
    void busy(() => o.exportPackets(format, scope));
  };
  form.querySelector<HTMLButtonElement>('[data-table]')!.onclick = () => {
    const scope = (form.querySelector<HTMLInputElement>('input[name=scope]:checked')?.value ?? 'all') as ExportScope;
    const format = (form.elements.namedItem('tableFormat') as HTMLSelectElement).value as 'csv' | 'json';
    void busy(() => o.exportTable(format, scope));
  };
  const choices = (): AnonymizeChoices => ({
    removePayload: (form.elements.namedItem('anonPayload') as HTMLInputElement).checked,
    scrubDnsNames: (form.elements.namedItem('anonDns') as HTMLInputElement).checked,
    normalizeTime: (form.elements.namedItem('anonTime') as HTMLInputElement).checked,
  });
  const scopeNow = () => (form.querySelector<HTMLInputElement>('input[name=scope]:checked')?.value ?? 'all') as ExportScope;
  const previewBox = form.querySelector<HTMLElement>('[data-anon-preview]')!;
  const dnsBox = form.elements.namedItem('anonDns') as HTMLInputElement;
  const payloadBox = form.elements.namedItem('anonPayload') as HTMLInputElement;
  const syncDns = () => { dnsBox.disabled = payloadBox.checked; };
  payloadBox.onchange = syncDns;
  syncDns();
  form.querySelector<HTMLButtonElement>('[data-anon-preview-btn]')!.onclick = async () => {
    status.textContent = t('save.working');
    try {
      const p = await o.previewAnonymized(choices(), scopeNow());
      previewBox.innerHTML = renderPreview(p);
    } catch { previewBox.textContent = ''; }
    status.textContent = '';
  };
  form.querySelector<HTMLButtonElement>('[data-anon-export]')!.onclick = () => void busy(() => o.exportAnonymized(choices(), scopeNow()));
  if (!dialog.open) dialog.showModal();
}

function renderPreview(p: AnonymizePreview): string {
  const rows = p.examples.map((e) => `<tr><td>${escapeHtml(t(`save.anon.kind.${e.kind}`))}</td><td>${escapeHtml(e.from)}</td><td>${escapeHtml(e.to)}</td></tr>`).join('');
  return `<p>${escapeHtml(t('save.anon.summary', {
    packets: formatNumber(p.packets), ips: formatNumber(p.ipAddresses), macs: formatNumber(p.macAddresses), names: formatNumber(p.dnsNames),
  }))}${p.skipped ? ' ' + escapeHtml(t('save.anon.skipped', { count: formatNumber(p.skipped) })) : ''}</p>
    <table class="anon-table"><thead><tr><th>${escapeHtml(t('save.anon.kind.title'))}</th><th>${escapeHtml(t('save.anon.before'))}</th><th>${escapeHtml(t('save.anon.after'))}</th></tr></thead><tbody>${rows}</tbody></table>`;
}
