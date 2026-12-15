// Update dialog (O3, section 14): changelog + "Update now / Later / Skip this version",
// download progress (size, speed, remaining time) and the "What's new" window after an update.
import { api } from '../api';
import { contentLanguage, t } from '../i18n';
import { escapeHtml, formatBytes, formatDuration } from '../format';
import type { UpdateStatus } from '../types';

let dismissedVersion: string | null = null;

/** Shows, updates or hides the update dialog for the given status. */
export function renderUpdateDialog(dialog: HTMLDialogElement, status: UpdateStatus): void {
  if (status.justUpdated) {
    renderWhatsNew(dialog, status);
    return;
  }

  const busy = status.phase === 'downloading' || status.phase === 'verifying' || status.phase === 'restarting';
  const offer = status.phase === 'available' && !status.skipped && status.latestVersion !== null &&
    (status.mandatory || dismissedVersion !== status.latestVersion);
  if (!offer && !busy && !(status.phase === 'error' && dialog.dataset.kind === 'update')) {
    if (dialog.dataset.kind === 'update' && dialog.open) dialog.close();
    return;
  }

  const changelog = status.changelog ? (contentLanguage() === 'en' ? status.changelog.en : status.changelog.tr) : '';
  const progress = status.progress;
  dialog.dataset.kind = 'update';
  dialog.innerHTML = `
    <div class="update">
      <h2>${escapeHtml(t('update.title', { version: status.latestVersion ?? '' }))}</h2>
      <p class="muted">${escapeHtml(t('update.current', { version: status.currentVersion }))} · ${escapeHtml(t('update.size', { size: formatBytes(status.downloadBytes) }))}</p>
      ${status.mandatory ? `<p class="warn">${escapeHtml(t('update.mandatory'))}</p>` : ''}
      ${changelog ? `<h3>${escapeHtml(t('update.changelog'))}</h3><pre class="changelog">${escapeHtml(changelog)}</pre>` : ''}
      ${busy ? renderProgress(status) : ''}
      ${progress ? `<progress max="1" value="${progress.bytesTotal ? progress.bytesDone / progress.bytesTotal : 0}"></progress>` : ''}
      ${status.errorCode ? `<p class="error-text">${escapeHtml(t(status.errorCode))}</p>` : ''}
      ${!status.canInstall && status.cannotInstallReason ? `<p class="muted">${escapeHtml(t(status.cannotInstallReason))}</p>` : ''}
      <div class="dialog-actions">
        ${status.mandatory || busy ? '<span></span>' : `<button type="button" class="ghost" data-skip>${escapeHtml(t('update.skip'))}</button>`}
        <span class="grow"></span>
        ${status.mandatory || busy ? '' : `<button type="button" class="ghost" data-later>${escapeHtml(t('update.later'))}</button>`}
        <button type="button" data-now ${status.canInstall && !busy ? '' : 'disabled'}>${escapeHtml(t('update.now'))}</button>
      </div>
    </div>`;

  dialog.querySelector<HTMLButtonElement>('[data-now]')?.addEventListener('click', () => void api.installUpdate());
  dialog.querySelector<HTMLButtonElement>('[data-later]')?.addEventListener('click', () => {
    dismissedVersion = status.latestVersion;
    dialog.close();
  });
  dialog.querySelector<HTMLButtonElement>('[data-skip]')?.addEventListener('click', async () => {
    await api.skipUpdate();
    dialog.close();
  });
  // A mandatory update cannot be dismissed with Esc.
  dialog.oncancel = (e) => { if (status.mandatory || busy) e.preventDefault(); };
  if (!dialog.open) dialog.showModal();
}

function renderProgress(status: UpdateStatus): string {
  if (status.phase === 'verifying') return `<p>${escapeHtml(t('update.verifying'))}</p>`;
  if (status.phase === 'restarting') return `<p>${escapeHtml(t('update.restarting'))}</p>`;
  const p = status.progress;
  if (!p) return '';
  return `<p>${escapeHtml(t('update.downloading', {
    done: formatBytes(p.bytesDone),
    total: formatBytes(p.bytesTotal),
    speed: formatBytes(p.bytesPerSecond),
    eta: p.remainingSeconds === null ? '—' : formatDuration(p.remainingSeconds),
  }))}</p>`;
}

function renderWhatsNew(dialog: HTMLDialogElement, status: UpdateStatus): void {
  const done = status.justUpdated!;
  const changelog = done.changelog ? (contentLanguage() === 'en' ? done.changelog.en : done.changelog.tr) : '';
  dialog.dataset.kind = 'whats-new';
  dialog.innerHTML = `
    <div class="update">
      ${done.succeeded
        ? `<h2>${escapeHtml(t('update.whatsNew', { version: done.toVersion }))}</h2>${changelog ? `<pre class="changelog">${escapeHtml(changelog)}</pre>` : ''}`
        : `<h2>${escapeHtml(t('update.title', { version: done.toVersion }))}</h2><p class="error-text">${escapeHtml(t('update.failed', { error: done.error ?? '?' }))}</p>`}
      <div class="dialog-actions"><span class="grow"></span><button type="button" data-close>${escapeHtml(t('update.close'))}</button></div>
    </div>`;
  dialog.querySelector<HTMLButtonElement>('[data-close]')!.onclick = async () => {
    await api.acknowledgeUpdate();
    dialog.close();
  };
  if (!dialog.open) dialog.showModal();
}
