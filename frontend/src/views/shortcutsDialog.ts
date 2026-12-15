// G6 — "?" screen listing every keyboard shortcut. Item 23: each action can get its own key combination.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { activeShortcuts, comboFromEvent, conflictFor, SHORTCUTS, shortcutOverrides, setShortcutOverrides, type ShortcutAction } from '../shortcuts';

/** `onChange` receives the full override map after every edit so the caller can save it. */
export function openShortcutsDialog(dialog: HTMLDialogElement, onChange?: (overrides: Record<string, string>) => void): void {
  let capturing: ShortcutAction | null = null;
  let message = '';
  const actions = [...new Set(SHORTCUTS.map((s) => s.action))];
  const render = (): void => {
    const changed = shortcutOverrides();
    dialog.innerHTML = `
    <form method="dialog" class="shortcuts">
      <h2>${escapeHtml(t('shortcuts.title'))}</h2>
      ${onChange ? `<p class="muted small">${escapeHtml(t('shortcuts.editHint'))}</p>` : ''}
      <table>
        ${actions.map((a) => {
          const keys = activeShortcuts().filter((s) => s.action === a).map((s) => s.keys).join('  ');
          return `<tr><td>${capturing === a ? `<kbd class="capturing">${escapeHtml(t('shortcuts.pressKeys'))}</kbd>` : `<kbd>${escapeHtml(keys)}</kbd>`}</td><td>${escapeHtml(t(`shortcuts.${a}`))}</td>
          ${onChange ? `<td><button type="button" class="ghost" data-change="${a}">${escapeHtml(t('shortcuts.change'))}</button>${changed[a] ? ` <button type="button" class="ghost" data-reset="${a}">${escapeHtml(t('shortcuts.reset'))}</button>` : ''}</td>` : ''}</tr>`;
        }).join('')}
      </table>
      <p class="warn-note" role="status">${escapeHtml(message)}</p>
      <div class="actions"><button type="submit">${escapeHtml(t('detail.close'))}</button></div>
    </form>`;
  };
  const save = (next: Record<string, string>): void => { setShortcutOverrides(next); onChange?.(next); };
  dialog.onclick = (e) => {
    const b = (e.target as HTMLElement).closest<HTMLElement>('button');
    if (!b || !onChange) return;
    if (b.dataset.change) { capturing = b.dataset.change as ShortcutAction; message = ''; render(); dialog.focus(); }
    else if (b.dataset.reset) { const next = shortcutOverrides(); delete next[b.dataset.reset]; save(next); message = ''; render(); }
  };
  dialog.onkeydown = (e) => {
    if (!capturing) return;
    if (e.key === 'Escape') { capturing = null; message = ''; render(); e.stopPropagation(); e.preventDefault(); return; }
    const combo = comboFromEvent(e);
    e.preventDefault();
    if (!combo) return;
    const clash = conflictFor(combo, capturing);
    if (clash) { message = t('shortcuts.conflict', { keys: combo, action: t(`shortcuts.${clash}`) }); capturing = null; render(); return; }
    save({ ...shortcutOverrides(), [capturing]: combo });
    capturing = null; message = '';
    render();
  };
  render();
  if (!dialog.open) dialog.showModal();
}
