// P10 — column editor: show/hide and reorder built-in columns, add any protocol field
// (e.g. ip.ttl, tcp.window_size) as a column, restore the defaults.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { icon } from '../icons';
import { BUILTIN_COLUMNS, columnKey, DEFAULT_COLUMNS, isField, moveColumn, type ColumnSetting } from '../columns';

const FIELD_PATTERN = /^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$/i;

/** Field keys are what the server's FieldValue matches against; keep the input strict. */
export function normalizeFieldKey(text: string): string | null {
  const key = text.trim();
  return FIELD_PATTERN.test(key) && key.length <= 80 ? key : null;
}

export function openColumnDialog(dialog: HTMLDialogElement, current: readonly ColumnSetting[], onSave: (columns: ColumnSetting[]) => void): void {
  let columns = current.map((c) => ({ ...c }));
  const title = (c: ColumnSetting) => (isField(c) ? c.title || c.field! : t(`packets.${c.id}`));

  const render = () => {
    const shown = new Set(columns.filter((c) => !isField(c)).map((c) => c.id));
    const hidden = BUILTIN_COLUMNS.filter((id) => !shown.has(id));
    dialog.innerHTML = `
      <form method="dialog" class="columns-dialog">
        <h2>${escapeHtml(t('columns.title'))}</h2>
        <ol class="col-list">
          ${columns.map((c, i) => `<li data-i="${i}">
            <span class="col-name">${escapeHtml(title(c))}${isField(c) ? ` <span class="muted mono">${escapeHtml(c.field!)}</span>` : ''}</span>
            <button type="button" class="ghost icon" data-up="${i}" aria-label="${escapeHtml(t('columns.up'))}" ${i === 0 ? 'disabled' : ''}>↑</button>
            <button type="button" class="ghost icon" data-down="${i}" aria-label="${escapeHtml(t('columns.down'))}" ${i === columns.length - 1 ? 'disabled' : ''}>↓</button>
            <button type="button" class="ghost icon" data-remove="${i}" aria-label="${escapeHtml(t('columns.remove'))}" ${columns.length === 1 ? 'disabled' : ''}>${icon('close', 12)}</button>
          </li>`).join('')}
        </ol>
        <div class="col-add">
          <select data-builtin ${hidden.length === 0 ? 'disabled' : ''}>
            <option value="">${escapeHtml(t('columns.addBuiltin'))}</option>
            ${hidden.map((id) => `<option value="${id}">${escapeHtml(t(`packets.${id}`))}</option>`).join('')}
          </select>
        </div>
        <div class="col-add">
          <input type="text" data-field spellcheck="false" placeholder="${escapeHtml(t('columns.fieldPlaceholder'))}" aria-label="${escapeHtml(t('columns.addField'))}" />
          <button type="button" data-add-field>${escapeHtml(t('columns.addField'))}</button>
        </div>
        <p class="muted" data-error></p>
        <div class="dialog-actions">
          <button type="button" class="ghost" data-reset>${escapeHtml(t('columns.reset'))}</button>
          <span class="spacer"></span>
          <button value="cancel" class="ghost">${escapeHtml(t('settings.cancel'))}</button>
          <button type="button" data-ok>${escapeHtml(t('columns.apply'))}</button>
        </div>
      </form>`;
    const q = <T extends HTMLElement>(s: string) => dialog.querySelector<T>(s)!;
    dialog.querySelectorAll<HTMLElement>('[data-up]').forEach((b) => b.addEventListener('click', () => { columns = moveColumn(columns, Number(b.dataset.up), Number(b.dataset.up) - 1); render(); }));
    dialog.querySelectorAll<HTMLElement>('[data-down]').forEach((b) => b.addEventListener('click', () => { columns = moveColumn(columns, Number(b.dataset.down), Number(b.dataset.down) + 1); render(); }));
    dialog.querySelectorAll<HTMLElement>('[data-remove]').forEach((b) => b.addEventListener('click', () => { columns.splice(Number(b.dataset.remove), 1); render(); }));
    q<HTMLSelectElement>('[data-builtin]').addEventListener('change', (e) => {
      const id = (e.target as HTMLSelectElement).value;
      if (id) { columns.push({ id }); render(); }
    });
    const addField = () => {
      const input = q<HTMLInputElement>('[data-field]');
      const key = normalizeFieldKey(input.value);
      if (!key) { q('[data-error]').textContent = t('columns.badField'); return; }
      if (!columns.some((c) => columnKey(c) === `field:${key}`)) columns.push({ id: 'field', field: key });
      render();
    };
    q('[data-add-field]').addEventListener('click', addField);
    q<HTMLInputElement>('[data-field]').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); addField(); } });
    q('[data-reset]').addEventListener('click', () => { columns = DEFAULT_COLUMNS.map((c) => ({ ...c })); render(); });
    q('[data-ok]').addEventListener('click', () => { onSave(columns); dialog.close(); });
  };
  render();
  if (!dialog.open) dialog.showModal();
}
