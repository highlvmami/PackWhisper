// P9 — colouring rules editor. Rules are display filters (G1 syntax) in priority order;
// the first enabled rule that matches tints the packet row.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { moveColumn } from '../columns';
import { DEFAULT_RULES, rulesFromFile, rulesToFile, safeColor, type ColoringRule } from '../coloring';
import { saveBlob } from '../exportImage';
import { parseFilter } from '../filter';

export function openColoringDialog(
  dialog: HTMLDialogElement,
  current: readonly ColoringRule[],
  enabled: boolean,
  onSave: (rules: ColoringRule[], enabled: boolean) => void,
): void {
  let rules = current.map((r) => ({ ...r }));
  let on = enabled;
  const ruleName = (r: ColoringRule) => (DEFAULT_RULES.some((d) => d.name === r.name) ? t(`coloring.names.${r.name}`) : r.name);

  const render = () => {
    dialog.innerHTML = `
      <form method="dialog" class="coloring-dialog">
        <h2>${escapeHtml(t('coloring.title'))}</h2>
        <label class="check"><input type="checkbox" data-on ${on ? 'checked' : ''} /> ${escapeHtml(t('coloring.enable'))}</label>
        <p class="muted">${escapeHtml(t('coloring.help'))}</p>
        <ol class="rule-list">
          ${rules.map((r, i) => {
            const parsed = parseFilter(r.filter);
            return `<li data-i="${i}">
              <input type="checkbox" data-en="${i}" ${r.enabled ? 'checked' : ''} aria-label="${escapeHtml(t('coloring.enabled'))}" />
              <input type="color" data-color="${i}" value="${safeColor(r.color) ?? '#888888'}" aria-label="${escapeHtml(t('coloring.color'))}" />
              <input type="text" data-name="${i}" value="${escapeHtml(ruleName(r))}" aria-label="${escapeHtml(t('coloring.name'))}" />
              <input type="text" class="mono ${parsed.ok ? '' : 'invalid'}" data-filter="${i}" value="${escapeHtml(r.filter)}" spellcheck="false" aria-label="${escapeHtml(t('coloring.filter'))}" ${parsed.ok ? '' : `title="${escapeHtml(t(parsed.error, { token: parsed.token }))}"`} />
              <button type="button" class="ghost icon" data-up="${i}" ${i === 0 ? 'disabled' : ''} aria-label="${escapeHtml(t('columns.up'))}">↑</button>
              <button type="button" class="ghost icon" data-down="${i}" ${i === rules.length - 1 ? 'disabled' : ''} aria-label="${escapeHtml(t('columns.down'))}">↓</button>
              <button type="button" class="ghost icon" data-del="${i}" aria-label="${escapeHtml(t('columns.remove'))}">✕</button>
            </li>`;
          }).join('')}
        </ol>
        <div class="dialog-actions">
          <button type="button" class="ghost" data-add>${escapeHtml(t('coloring.add'))}</button>
          <button type="button" class="ghost" data-reset>${escapeHtml(t('coloring.reset'))}</button>
          <button type="button" class="ghost" data-export>${escapeHtml(t('coloring.export'))}</button>
          <button type="button" class="ghost" data-import>${escapeHtml(t('coloring.import'))}</button>
          <input type="file" accept=".json,application/json" hidden data-file />
          <span class="spacer"></span>
          <button value="cancel" class="ghost">${escapeHtml(t('settings.cancel'))}</button>
          <button type="button" data-ok>${escapeHtml(t('columns.apply'))}</button>
        </div>
      </form>`;
    const q = (s: string) => dialog.querySelector<HTMLElement>(s)!;
    const sync = () => {
      on = q('[data-on]') instanceof HTMLInputElement && (q('[data-on]') as HTMLInputElement).checked;
      dialog.querySelectorAll<HTMLInputElement>('[data-en]').forEach((el) => { rules[Number(el.dataset.en)].enabled = el.checked; });
      dialog.querySelectorAll<HTMLInputElement>('[data-color]').forEach((el) => { rules[Number(el.dataset.color)].color = el.value; });
      dialog.querySelectorAll<HTMLInputElement>('[data-name]').forEach((el) => { rules[Number(el.dataset.name)].name = el.value; });
      dialog.querySelectorAll<HTMLInputElement>('[data-filter]').forEach((el) => { rules[Number(el.dataset.filter)].filter = el.value; });
    };
    dialog.querySelectorAll<HTMLInputElement>('[data-filter]').forEach((el) => el.addEventListener('input', () => {
      const parsed = parseFilter(el.value);
      el.classList.toggle('invalid', !parsed.ok);
    }));
    dialog.querySelectorAll<HTMLElement>('[data-up]').forEach((b) => b.addEventListener('click', () => { sync(); rules = moveColumn(rules, Number(b.dataset.up), Number(b.dataset.up) - 1); render(); }));
    dialog.querySelectorAll<HTMLElement>('[data-down]').forEach((b) => b.addEventListener('click', () => { sync(); rules = moveColumn(rules, Number(b.dataset.down), Number(b.dataset.down) + 1); render(); }));
    dialog.querySelectorAll<HTMLElement>('[data-del]').forEach((b) => b.addEventListener('click', () => { sync(); rules.splice(Number(b.dataset.del), 1); render(); }));
    q('[data-add]').addEventListener('click', () => { sync(); rules.push({ name: t('coloring.newRule'), filter: '', color: '#38bdf8', enabled: true }); render(); });
    q('[data-reset]').addEventListener('click', () => { sync(); rules = DEFAULT_RULES.map((r) => ({ ...r })); render(); });
    q('[data-export]').addEventListener('click', () => { sync(); saveBlob(new Blob([rulesToFile(rules)], { type: 'application/json' }), 'colour-rules.json'); });
    q('[data-import]').addEventListener('click', () => q('[data-file]').click());
    q('[data-file]').addEventListener('change', async (e) => {
      const file = (e.target as HTMLInputElement).files?.[0];
      if (!file) return;
      const imported = rulesFromFile(await file.text());
      if (imported && imported.length > 0) { rules = imported; render(); }
      else dialog.querySelector('h2')!.insertAdjacentHTML('afterend', `<p class="warn-note" role="alert">${escapeHtml(t('coloring.importBad'))}</p>`);
    });
    q('[data-ok]').addEventListener('click', () => {
      sync();
      // Default rules keep their id as name so the translation survives a language change.
      const cleaned = rules.map((r, i) => {
        const original = current[i];
        const translated = original && DEFAULT_RULES.some((d) => d.name === original.name) && ruleName(original) === r.name;
        return { ...r, name: translated ? original.name : r.name.trim() || t('coloring.newRule'), filter: r.filter.trim() };
      });
      onSave(cleaned.filter((r) => r.filter !== '' || !r.enabled), on);
      dialog.close();
    });
  };
  render();
  if (!dialog.open) dialog.showModal();
}
