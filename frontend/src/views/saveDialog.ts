// A3 + G4 — "Kaydet" dialog: export packets as pcap/pcapng (all, the ones matching the
// display filter, or one connection) or save the whole session with bookmarks (.pwsession).
// Section 2: both files contain full packet contents, so the warning is always shown.
import { t } from '../i18n';
import { escapeHtml, formatNumber } from '../format';

export type ExportScope = 'all' | 'filtered' | 'connection';

export interface SaveDialogOptions {
  packets: number;
  filteredCount: number | null;
  connectionName: string | null;
  bookmarks: number;
  exportPackets: (format: 'pcapng' | 'pcap', scope: ExportScope) => Promise<void>;
  saveSession: () => Promise<void>;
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
  if (!dialog.open) dialog.showModal();
}
