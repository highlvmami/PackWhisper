// Npcap guidance (H2): explains what is missing and offers the official download page or
// an elevated restart. Never blocks the rest of the app.
import { api } from '../api';
import { t } from '../i18n';
import { escapeHtml } from '../format';
import type { NpcapStatus } from '../types';

const DOWNLOAD = 'https://npcap.com/#download';

export function renderNpcapBanner(host: HTMLElement, status: NpcapStatus | null, isDesktop: boolean): void {
  if (!status || status.canCapture) {
    host.hidden = true;
    host.innerHTML = '';
    return;
  }
  const base = `npcap.${status.state}`;
  const body = t(`${base}.body`, {
    installed: status.installedVersion ?? '?',
    minimum: status.minimumVersion,
    detail: status.detail ?? '-',
  });
  const showRestart = status.state === 'adminRequired' && isDesktop;
  const showDownload = status.state !== 'adminRequired';
  host.hidden = false;
  host.innerHTML = `
    <div class="banner-text">
      <strong>${escapeHtml(t(`${base}.title`))}</strong>
      <p>${escapeHtml(body)}</p>
      <p class="muted">${escapeHtml(t('npcap.otherFeatures'))}</p>
    </div>
    <div class="banner-actions">
      ${showDownload ? `<a class="button" href="${DOWNLOAD}" target="_blank" rel="noopener" data-download>${escapeHtml(t('npcap.download'))}</a>` : ''}
      ${showRestart ? `<button type="button" data-restart>${escapeHtml(t('npcap.restartAdmin'))}</button>` : ''}
    </div>`;

  host.querySelector<HTMLAnchorElement>('[data-download]')?.addEventListener('click', (e) => {
    if (isDesktop) {
      // Inside the app window, ask the desktop shell to open the default browser.
      e.preventDefault();
      void api.openExternal(DOWNLOAD);
    }
  });
  host.querySelector<HTMLButtonElement>('[data-restart]')?.addEventListener('click', () => void api.restartAsAdmin());
}
