// Network profile templates dialog: pick a place, see what changes, apply.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { PROFILE_TEMPLATES, type ProfileTemplate } from '../profileTemplates';

export function openProfileDialog(dialog: HTMLDialogElement, apply: (id: ProfileTemplate['id']) => void): void {
  dialog.innerHTML = `
    <form method="dialog" class="coloring-dialog">
      <h2>${escapeHtml(t('profiles.title'))}</h2>
      <p class="muted">${escapeHtml(t('profiles.help'))}</p>
      <ul class="profile-list">${PROFILE_TEMPLATES.map((p) => `<li>
        <div><strong>${escapeHtml(t(`profiles.items.${p.id}.name`))}</strong><p class="muted">${escapeHtml(t(`profiles.items.${p.id}.what`))}</p>
        <p class="muted">${escapeHtml(t('profiles.changes', { filter: p.captureFilter ?? t('profiles.none'), alerts: p.alertRules.length, memory: p.ringBufferMegabytes }))}</p></div>
        <button type="button" data-apply="${p.id}">${escapeHtml(t('profiles.apply'))}</button></li>`).join('')}</ul>
      <div class="dialog-actions"><span class="spacer"></span><button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button></div>
    </form>`;
  dialog.querySelectorAll<HTMLButtonElement>('[data-apply]').forEach((b) => b.addEventListener('click', () => {
    apply(b.dataset.apply as ProfileTemplate['id']);
    dialog.close();
  }));
  if (!dialog.open) dialog.showModal();
}
