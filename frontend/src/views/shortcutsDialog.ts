// G6 — "?" screen listing every keyboard shortcut.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { SHORTCUTS } from '../shortcuts';

export function openShortcutsDialog(dialog: HTMLDialogElement): void {
  dialog.innerHTML = `
    <form method="dialog" class="shortcuts">
      <h2>${escapeHtml(t('shortcuts.title'))}</h2>
      <table>
        ${SHORTCUTS.map((s) => `<tr><td><kbd>${escapeHtml(s.keys)}</kbd></td><td>${escapeHtml(t(`shortcuts.${s.action}`))}</td></tr>`).join('')}
      </table>
      <div class="actions"><button type="submit">${escapeHtml(t('detail.close'))}</button></div>
    </form>`;
  if (!dialog.open) dialog.showModal();
}
