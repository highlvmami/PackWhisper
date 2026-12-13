// P16 — start screen shown in the packet list area while no capture exists: the primary
// actions plus the recently opened files. Recent entries store only name and path.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { icon } from '../icons';
import type { RecentFile } from '../types';

export interface StartScreenHandlers {
  startCapture: () => void;
  openFile: () => void;
  openRecent: (file: RecentFile) => void;
  clearRecent: () => void;
  openDemo: () => void;
  canCapture: () => boolean;
}

export function renderStartScreen(host: HTMLElement, recent: readonly RecentFile[], h: StartScreenHandlers): void {
  host.innerHTML = `
    <div class="start-screen">
      <img alt="" src="/branding/logo.svg" width="56" height="56" />
      <h1>${escapeHtml(t('start.title'))}</h1>
      <p class="muted">${escapeHtml(t('start.subtitle'))}</p>
      <div class="start-actions">
        <button type="button" data-capture ${h.canCapture() ? '' : 'disabled'}>${icon('start', 16)} ${escapeHtml(t('start.capture'))}</button>
        <button type="button" class="ghost" data-open>${icon('open', 16)} ${escapeHtml(t('start.open'))} <kbd>Ctrl+O</kbd></button>
        <button type="button" class="ghost" data-demo>${icon('file', 16)} ${escapeHtml(t('start.demo'))}</button>
      </div>
      <p class="muted start-drop">${escapeHtml(t('start.drop'))}</p>
      <section class="start-recent" aria-label="${escapeHtml(t('start.recent'))}">
        <h2>${escapeHtml(t('start.recent'))}${recent.length ? ` <button type="button" class="ghost link" data-clear>${escapeHtml(t('start.clear'))}</button>` : ''}</h2>
        ${recent.length === 0 ? `<p class="muted">${escapeHtml(t('start.noRecent'))}</p>` : `<ul>
          ${recent.map((f, i) => `<li><button type="button" class="ghost recent-item" data-recent="${i}" ${f.path ? '' : 'disabled'} title="${escapeHtml(f.path ?? t('start.noPath'))}">
            ${icon('file', 14)}<span class="recent-name">${escapeHtml(f.name)}</span>
            <span class="muted recent-path">${escapeHtml(f.path ?? t('start.noPath'))}</span></button></li>`).join('')}
        </ul>`}
      </section>
    </div>`;
  host.querySelector('[data-capture]')!.addEventListener('click', h.startCapture);
  host.querySelector('[data-open]')!.addEventListener('click', h.openFile);
  host.querySelector('[data-demo]')!.addEventListener('click', h.openDemo);
  host.querySelector('[data-clear]')?.addEventListener('click', h.clearRecent);
  host.querySelectorAll<HTMLElement>('[data-recent]').forEach((b) => b.addEventListener('click', () => h.openRecent(recent[Number(b.dataset.recent)])));
}
