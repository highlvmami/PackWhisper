// Capture alerts editor: rules in display-filter syntax plus the notices raised so far.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { parseFilter } from '../filter';
import { ALERT_TEMPLATES, type AlertHit, type AlertRule } from '../alerts';

export function openAlertsDialog(
  dialog: HTMLDialogElement,
  current: readonly AlertRule[],
  history: readonly (AlertHit & { at: number })[],
  gotoPacket: (n: number) => void,
  onSave: (rules: AlertRule[]) => void,
): void {
  let rules = current.map((r) => ({ ...r }));
  const render = () => {
    dialog.innerHTML = `
      <form method="dialog" class="coloring-dialog">
        <h2>${escapeHtml(t('alerts.title'))}</h2>
        <p class="muted">${escapeHtml(t('alerts.help'))}</p>
        <ol class="rule-list">
          ${rules.map((r, i) => {
            const parsed = parseFilter(r.filter);
            return `<li data-i="${i}">
              <input type="checkbox" data-en="${i}" ${r.enabled ? 'checked' : ''} aria-label="${escapeHtml(t('coloring.enabled'))}" />
              <input type="text" data-name="${i}" value="${escapeHtml(r.name)}" aria-label="${escapeHtml(t('coloring.name'))}" />
              <input type="text" class="mono ${parsed.ok ? '' : 'invalid'}" data-filter="${i}" value="${escapeHtml(r.filter)}" spellcheck="false" aria-label="${escapeHtml(t('coloring.filter'))}" ${parsed.ok ? '' : `title="${escapeHtml(t(parsed.error, { token: parsed.token }))}"`} />
              <button type="button" class="ghost icon" data-del="${i}" aria-label="${escapeHtml(t('columns.remove'))}">✕</button>
            </li>`;
          }).join('') || `<li class="muted">${escapeHtml(t('alerts.none'))}</li>`}
        </ol>
        <label>${escapeHtml(t('alerts.addFrom'))}
          <select data-template><option value="">…</option>${ALERT_TEMPLATES.map((x) => `<option value="${x.id}">${escapeHtml(t(`alerts.templates.${x.id}`))}</option>`).join('')}</select>
        </label>
        <h3>${escapeHtml(t('alerts.recent'))}</h3>
        ${history.length === 0 ? `<p class="muted">${escapeHtml(t('alerts.noneYet'))}</p>` : `<ul class="alert-history">${[...history].reverse().slice(0, 30).map((h) =>
          `<li><button type="button" class="link" data-goto="${h.packet}">#${h.packet}</button> ${escapeHtml(h.rule)}${h.count > 1 ? ` (${h.count})` : ''}</li>`).join('')}</ul>`}
        <div class="dialog-actions">
          <button type="button" class="ghost" data-add>${escapeHtml(t('coloring.add'))}</button>
          <span class="spacer"></span>
          <button value="cancel" class="ghost">${escapeHtml(t('settings.cancel'))}</button>
          <button type="button" data-ok>${escapeHtml(t('columns.apply'))}</button>
        </div>
      </form>`;
    const sync = () => {
      dialog.querySelectorAll<HTMLInputElement>('[data-en]').forEach((el) => { rules[Number(el.dataset.en)].enabled = el.checked; });
      dialog.querySelectorAll<HTMLInputElement>('[data-name]').forEach((el) => { rules[Number(el.dataset.name)].name = el.value; });
      dialog.querySelectorAll<HTMLInputElement>('[data-filter]').forEach((el) => { rules[Number(el.dataset.filter)].filter = el.value; });
    };
    dialog.querySelectorAll<HTMLInputElement>('[data-filter]').forEach((el) => el.addEventListener('input', () => el.classList.toggle('invalid', !parseFilter(el.value).ok)));
    dialog.querySelectorAll<HTMLElement>('[data-del]').forEach((b) => b.addEventListener('click', () => { sync(); rules.splice(Number(b.dataset.del), 1); render(); }));
    dialog.querySelectorAll<HTMLElement>('[data-goto]').forEach((b) => b.addEventListener('click', () => { gotoPacket(Number(b.dataset.goto)); dialog.close(); }));
    dialog.querySelector('[data-add]')!.addEventListener('click', () => { sync(); rules.push({ name: t('alerts.newRule'), filter: '', enabled: true }); render(); });
    dialog.querySelector<HTMLSelectElement>('[data-template]')!.addEventListener('change', (e) => {
      const template = ALERT_TEMPLATES.find((x) => x.id === (e.target as HTMLSelectElement).value);
      if (!template) return;
      sync();
      rules.push({ name: t(`alerts.templates.${template.id}`), filter: template.filter, enabled: true });
      render();
    });
    dialog.querySelector('[data-ok]')!.addEventListener('click', () => {
      sync();
      onSave(rules.map((r) => ({ ...r, name: r.name.trim() || t('alerts.newRule'), filter: r.filter.trim() })).filter((r) => r.filter !== ''));
      dialog.close();
    });
  };
  render();
  if (!dialog.open) dialog.showModal();
}
