// Settings dialog (O4 skeleton): language, theme, open-in-browser, update check, reset; plugin list (O1).
import { api } from '../api';
import { language, t } from '../i18n';
import { escapeHtml } from '../format';
import type { AppSettings, UpdateStatus } from '../types';

export async function openSettingsDialog(
  dialog: HTMLDialogElement,
  settings: AppSettings,
  onChange: (next: AppSettings) => void,
  onUpdate: (status: UpdateStatus) => void,
): Promise<void> {
  const [plugins, profiles, update] = await Promise.all([
    api.plugins().catch(() => []),
    api.profiles().catch(() => null),
    api.update().catch(() => null),
  ]);
  dialog.innerHTML = `
    <form method="dialog" class="settings">
      <h2>${escapeHtml(t('settings.title'))}</h2>
      ${profiles ? `<p class="muted">${escapeHtml(t('settings.profile', { name: profiles.active }))}</p>` : ''}
      <label>${escapeHtml(t('settings.language'))}
        <select name="language">
          <option value="tr">Türkçe</option>
          <option value="en">English</option>
        </select>
      </label>
      <label>${escapeHtml(t('settings.theme'))}
        <select name="theme">
          ${(['dark', 'light', 'system', 'contrast'] as const).map((m) => `<option value="${m}">${escapeHtml(t(`settings.themes.${m}`))}</option>`).join('')}
        </select>
      </label>
      <label>${escapeHtml(t('perf.mode'))}
        <select name="performanceMode">
          ${(['auto', 'on', 'off'] as const).map((m) => `<option value="${m}">${escapeHtml(t(`perf.${m}`))}</option>`).join('')}
        </select>
      </label>
      <p class="muted small">${escapeHtml(t('perf.help'))}</p>
      <label class="check"><input type="checkbox" name="openInBrowser" /> ${escapeHtml(t('settings.openInBrowser'))}</label>
      <h3>${escapeHtml(t('settings.capture'))}</h3>
      <label>${escapeHtml(t('settings.ringBuffer'))}
        <input type="number" name="ringBufferMegabytes" min="50" max="32000" step="50" />
      </label>
      <p class="muted small">${escapeHtml(t('settings.ringBufferHelp'))}</p>
      <label>${escapeHtml(t('settings.ringBufferPackets'))}
        <input type="number" name="ringBufferPackets" min="0" step="10000" />
      </label>
      <h3>${escapeHtml(t('update.currentVersion'))}</h3>
      <div class="update-box" data-update-box></div>
      <label class="check"><input type="checkbox" name="autoUpdateCheck" /> ${escapeHtml(t('settings.autoUpdate'))}</label>
      <label>${escapeHtml(t('update.channel'))}
        <select name="updateChannel">
          <option value="stable">${escapeHtml(t('update.channels.stable'))}</option>
          <option value="beta">${escapeHtml(t('update.channels.beta'))}</option>
        </select>
      </label>
      <h3>${escapeHtml(t('settings.plugins'))}</h3>
      <ul class="plugins">
        ${plugins
          .map(
            (p) =>
              `<li><span>${escapeHtml(p.name)}</span> <span class="muted">${escapeHtml(p.version)} · ${escapeHtml(
                p.source === 'builtin' ? t('settings.pluginBuiltin') : p.source,
              )}</span></li>`,
          )
          .join('')}
      </ul>
      <div class="dialog-actions">
        <button type="button" class="ghost" data-reset>${escapeHtml(t('settings.reset'))}</button>
        <button value="close">${escapeHtml(t('detail.close'))}</button>
      </div>
    </form>`;

  const form = dialog.querySelector('form')!;
  const fill = (s: AppSettings) => {
    (form.elements.namedItem('language') as HTMLSelectElement).value = s.language;
    (form.elements.namedItem('theme') as HTMLSelectElement).value = s.theme;
    (form.elements.namedItem('performanceMode') as HTMLSelectElement).value = s.performanceMode ?? 'auto';
    (form.elements.namedItem('openInBrowser') as HTMLInputElement).checked = s.openInBrowser;
    (form.elements.namedItem('autoUpdateCheck') as HTMLInputElement).checked = s.autoUpdateCheck;
    (form.elements.namedItem('updateChannel') as HTMLSelectElement).value = s.updateChannel;
    (form.elements.namedItem('ringBufferMegabytes') as HTMLInputElement).value = String(s.ringBufferMegabytes);
    (form.elements.namedItem('ringBufferPackets') as HTMLInputElement).value = String(s.ringBufferPackets);
  };
  fill(settings);

  let current = settings;
  // "Sürümü kontrol et" (section 14): current version, last check, one-click manual check.
  const box = form.querySelector<HTMLDivElement>('[data-update-box]')!;
  const renderBox = (u: UpdateStatus | null) => {
    if (!u) { box.textContent = ''; return; }
    const last = u.lastCheck ? new Date(u.lastCheck).toLocaleString(language() === 'en' ? 'en-US' : 'tr-TR') : t('update.never');
    const line =
      u.phase === 'checking' ? t('update.checking')
      : u.phase === 'upToDate' ? t('update.upToDate')
      : u.phase === 'offline' ? t('update.offline')
      : u.phase === 'available' && u.skipped ? t('update.skipped', { version: u.latestVersion ?? '' })
      : u.phase === 'available' ? t('update.available', { version: u.latestVersion ?? '' })
      : u.errorCode ? t(u.errorCode) : '';
    box.innerHTML = `
      <div><strong>${escapeHtml(u.currentVersion)}</strong> · <span class="muted">${escapeHtml(t('update.lastCheck', { time: last }))}</span></div>
      <div class="muted">${escapeHtml(line)}</div>
      <button type="button" class="ghost" data-check ${u.phase === 'checking' ? 'disabled' : ''}>${escapeHtml(t('update.checkNow'))}</button>`;
    box.querySelector<HTMLButtonElement>('[data-check]')!.onclick = async () => {
      renderBox({ ...u, phase: 'checking' });
      const next = await api.checkUpdate();
      renderBox(next);
      onUpdate(next);
    };
  };
  renderBox(update);
  dialog.addEventListener('update-status', (e) => renderBox((e as CustomEvent<UpdateStatus>).detail));

  form.addEventListener('change', async () => {
    const next: AppSettings = {
      ...current,
      language: (form.elements.namedItem('language') as HTMLSelectElement).value,
      theme: (form.elements.namedItem('theme') as HTMLSelectElement).value as AppSettings['theme'],
      performanceMode: (form.elements.namedItem('performanceMode') as HTMLSelectElement).value as AppSettings['performanceMode'],
      openInBrowser: (form.elements.namedItem('openInBrowser') as HTMLInputElement).checked,
      autoUpdateCheck: (form.elements.namedItem('autoUpdateCheck') as HTMLInputElement).checked,
      updateChannel: (form.elements.namedItem('updateChannel') as HTMLSelectElement).value as AppSettings['updateChannel'],
      ringBufferMegabytes: Number((form.elements.namedItem('ringBufferMegabytes') as HTMLInputElement).value) || current.ringBufferMegabytes,
      ringBufferPackets: Math.max(0, Number((form.elements.namedItem('ringBufferPackets') as HTMLInputElement).value) || 0),
    };
    current = await api.saveSettings(next);
    onChange(current);
    // Re-render labels in the new language while the dialog stays open.
    if (next.language !== settings.language) void openSettingsDialog(dialog, current, onChange, onUpdate);
  });
  form.querySelector<HTMLButtonElement>('[data-reset]')!.onclick = async () => {
    current = await api.resetSettings();
    fill(current);
    onChange(current);
  };

  if (!dialog.open) dialog.showModal();
}
