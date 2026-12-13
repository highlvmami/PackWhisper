// I1 — guided tour: a few steps that point at parts of the window. Plain overlay, no library.
import { t } from './i18n';
import { escapeHtml } from './format';

export interface TourStep {
  /** CSS selector of the element to point at; null centres the card. */
  target: string | null;
  key: 'welcome' | 'modes' | 'capture' | 'list' | 'connections' | 'explain' | 'tabs' | 'menu' | 'done';
}

export const TOUR_STEPS: readonly TourStep[] = [
  { target: null, key: 'welcome' },
  { target: '[data-modes]', key: 'modes' },
  { target: '.capture-controls', key: 'capture' },
  { target: '[data-connections]', key: 'connections' },
  { target: '[data-page="packets"], [data-start-screen]', key: 'list' },
  { target: '[data-tabs]', key: 'tabs' },
  { target: '[data-explain]', key: 'explain' },
  { target: '[data-menubar]', key: 'menu' },
  { target: null, key: 'done' },
];

const DONE_KEY = 'packwhisper.tourDone';

export function tourSeen(): boolean {
  try { return localStorage.getItem(DONE_KEY) === '1'; } catch { return true; }
}

function markSeen(): void {
  try { localStorage.setItem(DONE_KEY, '1'); } catch { /* private mode */ }
}

/** Places the card next to the target, inside the window. */
export function cardPosition(target: DOMRect | null, card: { width: number; height: number }, view: { width: number; height: number }): { left: number; top: number } {
  const margin = 12;
  if (!target) return { left: Math.max(margin, (view.width - card.width) / 2), top: Math.max(margin, (view.height - card.height) / 3) };
  let top = target.bottom + margin;
  if (top + card.height > view.height - margin) top = Math.max(margin, target.top - card.height - margin);
  if (top + card.height > view.height - margin) top = Math.max(margin, (view.height - card.height) / 2);
  const left = Math.min(Math.max(margin, target.left), Math.max(margin, view.width - card.width - margin));
  return { left, top };
}

let active: HTMLElement | null = null;

export function startTour(): void {
  if (active) return;
  const steps = TOUR_STEPS.filter((s) => s.target === null || document.querySelector(s.target));
  let index = 0;
  const overlay = document.createElement('div');
  overlay.className = 'tour-overlay';
  overlay.innerHTML = `<div class="tour-spot" hidden></div>
    <div class="tour-card" role="dialog" aria-modal="true" aria-live="polite"></div>`;
  document.body.appendChild(overlay);
  active = overlay;
  const spot = overlay.querySelector<HTMLElement>('.tour-spot')!;
  const card = overlay.querySelector<HTMLElement>('.tour-card')!;

  const close = () => {
    markSeen();
    overlay.remove();
    document.removeEventListener('keydown', onKey, true);
    window.removeEventListener('resize', render);
    active = null;
  };
  const go = (delta: number) => {
    index += delta;
    if (index < 0) index = 0;
    if (index >= steps.length) close(); else render();
  };
  const onKey = (e: KeyboardEvent) => {
    if (e.key === 'Escape') { e.preventDefault(); close(); }
    else if (e.key === 'ArrowRight' || e.key === 'Enter') { e.preventDefault(); go(1); }
    else if (e.key === 'ArrowLeft') { e.preventDefault(); go(-1); }
  };

  function render(): void {
    const step = steps[index];
    const el = step.target ? document.querySelector<HTMLElement>(step.target) : null;
    const rect = el && !el.hidden ? el.getBoundingClientRect() : null;
    if (rect && rect.width > 0) {
      spot.hidden = false;
      Object.assign(spot.style, { left: `${rect.left - 4}px`, top: `${rect.top - 4}px`, width: `${rect.width + 8}px`, height: `${rect.height + 8}px` });
    } else {
      spot.hidden = true;
    }
    const last = index === steps.length - 1;
    card.innerHTML = `
      <h3>${escapeHtml(t(`tour.${step.key}.title`))}</h3>
      <p>${escapeHtml(t(`tour.${step.key}.text`))}</p>
      <div class="tour-actions">
        <span class="muted">${index + 1} / ${steps.length}</span>
        <span class="spacer"></span>
        <button type="button" class="ghost" data-skip>${escapeHtml(t('tour.skip'))}</button>
        ${index > 0 ? `<button type="button" class="ghost" data-prev>${escapeHtml(t('tour.back'))}</button>` : ''}
        <button type="button" data-next>${escapeHtml(last ? t('tour.finish') : t('tour.next'))}</button>
      </div>`;
    card.querySelector('[data-skip]')!.addEventListener('click', close);
    card.querySelector('[data-prev]')?.addEventListener('click', () => go(-1));
    card.querySelector<HTMLButtonElement>('[data-next]')!.addEventListener('click', () => go(1));
    const pos = cardPosition(rect && rect.width > 0 ? rect : null, { width: card.offsetWidth || 360, height: card.offsetHeight || 160 }, { width: window.innerWidth, height: window.innerHeight });
    card.style.left = `${pos.left}px`;
    card.style.top = `${pos.top}px`;
    card.querySelector<HTMLButtonElement>('[data-next]')!.focus();
  }

  document.addEventListener('keydown', onKey, true);
  window.addEventListener('resize', render);
  render();
}
