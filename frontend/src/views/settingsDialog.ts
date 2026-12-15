// Settings dialog (O4 skeleton): language, theme, open-in-browser, update check, reset; plugin list (O1).
import { api } from '../api';
import { locale, t } from '../i18n';
import { escapeHtml } from '../format';
import type { AppSettings, UpdateStatus } from '../types';

export async function openSettingsDialog(
  dialog: HTMLDialogElement,
  settings: AppSettings,
  onChange: (next: AppSettings) => void,
  onUpdate: (status: UpdateStatus) => void,
): Promise<void> {
  const [plugins, profiles, builtIn, update] = await Promise.all([
    api.plugins().catch(() => []),
    api.profiles().catch(() => null),
    api.builtInProfiles().catch(() => [] as string[]),
    api.update().catch(() => null),
  ]);
  dialog.innerHTML = `
    <form method="dialog" class="settings">
      <h2>${escapeHtml(t('settings.title'))}</h2>
      ${profiles ? `<h3>${escapeHtml(t('profileMgmt.title'))}</h3>
      <div class="profile-box">
        <label>${escapeHtml(t('profileMgmt.active'))}
          <select data-profile-select>${profiles.profiles.map((n) => `<option value="${escapeHtml(n)}" ${n === profiles.active ? 'selected' : ''}>${escapeHtml(n === 'default' ? t('profileMgmt.default') : n)}</option>`).join('')}</select>
        </label>
        <div class="row">
          <input type="text" maxlength="40" data-profile-name placeholder="${escapeHtml(t('profileMgmt.newName'))}" />
          <select data-profile-from>
            <option value="current">${escapeHtml(t('profileMgmt.fromCurrent'))}</option>
            <option value="empty">${escapeHtml(t('profileMgmt.fromEmpty'))}</option>
            ${builtIn.map((id) => `<option value="${id}">${escapeHtml(t(`profileMgmt.builtIn.${id}`))}</option>`).join('')}
          </select>
          <button type="button" class="ghost" data-profile-create>${escapeHtml(t('profileMgmt.create'))}</button>
        </div>
        <div class="row">
          <button type="button" class="ghost" data-profile-delete ${profiles.active === 'default' ? 'disabled' : ''}>${escapeHtml(t('profileMgmt.delete'))}</button>
          <button type="button" class="ghost" data-profile-export>${escapeHtml(t('profileMgmt.export'))}</button>
          <button type="button" class="ghost" data-profile-import>${escapeHtml(t('profileMgmt.import'))}</button>
          <input type="file" accept=".json,application/json" hidden data-profile-file />
        </div>
        <p class="muted small" data-profile-msg></p>
      </div>` : ''}
      <label>${escapeHtml(t('settings.language'))}
        <select name="language">
          <option value="tr">Türkçe</option>
          <option value="en">English</option>
          <option value="de">Deutsch (${escapeHtml(t('settings.machineTranslated'))})</option>
          <option value="es">Español (${escapeHtml(t('settings.machineTranslated'))})</option>
        </select>
      </label>
      <label>${escapeHtml(t('settings.theme'))}
        <select name="theme">
          ${(['dark', 'light', 'system', 'contrast'] as const).map((m) => `<option value="${m}">${escapeHtml(t(`settings.themes.${m}`))}</option>`).join('')}
        </select>
      </label>
      <label>${escapeHtml(t('settings.palette'))}
        <select name="palette">
          ${(['standard', 'colorBlind'] as const).map((m) => `<option value="${m}">${escapeHtml(t(`settings.palettes.${m}`))}</option>`).join('')}
        </select>
      </label>
      <p class="muted small">${escapeHtml(t('settings.paletteHelp'))}</p>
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
              `<li><label class="check"><input type="checkbox" data-plugin="${escapeHtml(p.id)}" ${p.enabled ? 'checked' : ''} /> <span>${escapeHtml(p.name)}</span></label> <span class="muted">${escapeHtml(p.version)} · ${escapeHtml(
                p.source === 'builtin' ? t('settings.pluginBuiltin') : p.source,
              )}</span></li>`,
          )
          .join('')}
      </ul>
      <p class="muted small">${escapeHtml(t('settings.pluginsHelp'))}</p>
      <div class="dialog-actions">
        <button type="button" class="ghost" data-reset>${escapeHtml(t('settings.reset'))}</button>
        <button value="close">${escapeHtml(t('detail.close'))}</button>
      </div>
    </form>`;

  const form = dialog.querySelector('form')!;
  const fill = (s: AppSettings) => {
    (form.elements.namedItem('language') as HTMLSelectElement).value = s.language;
    (form.elements.namedItem('theme') as HTMLSelectElement).value = s.theme;
    (form.elements.namedItem('palette') as HTMLSelectElement).value = s.palette;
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
    const last = u.lastCheck ? new Date(u.lastCheck).toLocaleString(locale()) : t('update.never');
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
      palette: (form.elements.namedItem('palette') as HTMLSelectElement).value as AppSettings['palette'],
      performanceMode: (form.elements.namedItem('performanceMode') as HTMLSelectElement).value as AppSettings['performanceMode'],
      openInBrowser: (form.elements.namedItem('openInBrowser') as HTMLInputElement).checked,
      autoUpdateCheck: (form.elements.namedItem('autoUpdateCheck') as HTMLInputElement).checked,
      updateChannel: (form.elements.namedItem('updateChannel') as HTMLSelectElement).value as AppSettings['updateChannel'],
      ringBufferMegabytes: Number((form.elements.namedItem('ringBufferMegabytes') as HTMLInputElement).value) || current.ringBufferMegabytes,
      ringBufferPackets: Math.max(0, Number((form.elements.namedItem('ringBufferPackets') as HTMLInputElement).value) || 0),
      disabledPlugins: [...form.querySelectorAll<HTMLInputElement>('[data-plugin]')].filter((c) => !c.checked).map((c) => c.dataset.plugin!),
    };
    current = await api.saveSettings(next);
    onChange(current);
    // Re-render labels in the new language while the dialog stays open.
    if (next.language !== settings.language) void openSettingsDialog(dialog, current, onChange, onUpdate);
  });
  // Profile management (O4): every change reloads the window so all panels pick up the new settings.
  const msg = form.querySelector<HTMLElement>('[data-profile-msg]');
  const say = (key: string, vars?: Record<string, string>) => { if (msg) msg.textContent = t(key, vars); };
  const guard = async (work: () => Promise<void>) => {
    try { await work(); } catch (e) { say(e instanceof Error && e.message.startsWith('errors.') ? e.message : 'profileMgmt.failed'); }
  };
  form.querySelector<HTMLSelectElement>('[data-profile-select]')?.addEventListener('change', (e) => {
    void guard(async () => { await api.activateProfile((e.target as HTMLSelectElement).value); location.reload(); });
  });
  form.querySelector<HTMLButtonElement>('[data-profile-create]')?.addEventListener('click', () => {
    void guard(async () => {
      const name = form.querySelector<HTMLInputElement>('[data-profile-name]')!.value.trim();
      const from = form.querySelector<HTMLSelectElement>('[data-profile-from]')!.value;
      const made = await api.createProfile(name, from);
      await api.activateProfile(made.name);
      location.reload();
    });
  });
  form.querySelector<HTMLButtonElement>('[data-profile-delete]')?.addEventListener('click', () => {
    void guard(async () => {
      if (!profiles || !window.confirm(t('profileMgmt.confirmDelete', { name: profiles.active }))) return;
      await api.deleteProfile(profiles.active);
      location.reload();
    });
  });
  form.querySelector<HTMLButtonElement>('[data-profile-export]')?.addEventListener('click', () => {
    void guard(async () => {
      const file = await api.exportProfile();
      const url = URL.createObjectURL(new Blob([JSON.stringify(file, null, 2)], { type: 'application/json' }));
      const a = document.createElement('a');
      a.href = url;
      a.download = `${profiles?.active ?? 'profile'}.pwprofile.json`;
      a.click();
      URL.revokeObjectURL(url);
      say('profileMgmt.exported');
    });
  });
  const fileInput = form.querySelector<HTMLInputElement>('[data-profile-file]');
  form.querySelector<HTMLButtonElement>('[data-profile-import]')?.addEventListener('click', () => fileInput?.click());
  fileInput?.addEventListener('change', () => {
    void guard(async () => {
      const f = fileInput.files?.[0];
      if (!f) return;
      const made = await api.importProfile(JSON.parse(await f.text()));
      await api.activateProfile(made.name);
      location.reload();
    });
  });
  form.querySelector<HTMLButtonElement>('[data-reset]')!.onclick = async () => {
    current = await api.resetSettings();
    fill(current);
    onChange(current);
  };

  if (!dialog.open) dialog.showModal();
}
