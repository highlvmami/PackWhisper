// Settings dialog (O4 skeleton): language, theme, open-in-browser, update check, reset; plugin list (O1).
import { api } from '../api';
import { t } from '../i18n';
import { escapeHtml } from '../format';
import type { AppSettings } from '../types';

export async function openSettingsDialog(
  dialog: HTMLDialogElement,
  settings: AppSettings,
  onChange: (next: AppSettings) => void,
): Promise<void> {
  const [plugins, profiles] = await Promise.all([api.plugins().catch(() => []), api.profiles().catch(() => null)]);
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
          ${(['dark', 'light', 'system'] as const).map((m) => `<option value="${m}">${escapeHtml(t(`settings.themes.${m}`))}</option>`).join('')}
        </select>
      </label>
      <label class="check"><input type="checkbox" name="openInBrowser" /> ${escapeHtml(t('settings.openInBrowser'))}</label>
      <label class="check"><input type="checkbox" name="autoUpdateCheck" /> ${escapeHtml(t('settings.autoUpdate'))}</label>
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
    (form.elements.namedItem('openInBrowser') as HTMLInputElement).checked = s.openInBrowser;
    (form.elements.namedItem('autoUpdateCheck') as HTMLInputElement).checked = s.autoUpdateCheck;
  };
  fill(settings);

  let current = settings;
  form.addEventListener('change', async () => {
    const next: AppSettings = {
      ...current,
      language: (form.elements.namedItem('language') as HTMLSelectElement).value,
      theme: (form.elements.namedItem('theme') as HTMLSelectElement).value as AppSettings['theme'],
      openInBrowser: (form.elements.namedItem('openInBrowser') as HTMLInputElement).checked,
      autoUpdateCheck: (form.elements.namedItem('autoUpdateCheck') as HTMLInputElement).checked,
    };
    current = await api.saveSettings(next);
    onChange(current);
    // Re-render labels in the new language while the dialog stays open.
    if (next.language !== settings.language) void openSettingsDialog(dialog, current, onChange);
  });
  form.querySelector<HTMLButtonElement>('[data-reset]')!.onclick = async () => {
    current = await api.resetSettings();
    fill(current);
    onChange(current);
  };

  if (!dialog.open) dialog.showModal();
}
