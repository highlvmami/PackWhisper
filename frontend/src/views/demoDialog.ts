// I1 — demo captures: open a ready-made capture to try the app without Npcap, or start the tour.
import { t } from '../i18n';
import { escapeHtml } from '../format';

export function openDemoDialog(dialog: HTMLDialogElement, ids: readonly string[], open: (id: string) => void, tour: () => void): void {
  dialog.innerHTML = `
    <form method="dialog" class="coloring-dialog">
      <h2>${escapeHtml(t('demo.title'))}</h2>
      <p class="muted">${escapeHtml(t('demo.help'))}</p>
      <ul class="profile-list">${ids.map((id) => `<li>
        <div><strong>${escapeHtml(t(`demo.items.${id}.name`))}</strong><p class="muted">${escapeHtml(t(`demo.items.${id}.what`))}</p></div>
        <button type="button" data-demo="${escapeHtml(id)}">${escapeHtml(t('demo.open'))}</button></li>`).join('')}
        ${ids.length === 0 ? `<li class="muted">${escapeHtml(t('demo.none'))}</li>` : ''}
      </ul>
      <div class="dialog-actions">
        <button type="button" class="ghost" data-tour>${escapeHtml(t('demo.tour'))}</button>
        <span class="spacer"></span>
        <button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button>
      </div>
    </form>`;
  dialog.querySelectorAll<HTMLButtonElement>('[data-demo]').forEach((b) => b.addEventListener('click', () => {
    dialog.close();
    open(b.dataset.demo!);
  }));
  dialog.querySelector('[data-tour]')!.addEventListener('click', () => { dialog.close(); tour(); });
  if (!dialog.open) dialog.showModal();
}
