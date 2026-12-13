// Packet journey dialog: plays the wrapping and unwrapping of the layers step by step.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { journeySteps, layerWeights } from '../journey';
import type { PacketDetail } from '../types';

const COLORS = ['#64748b', '#2563eb', '#16a34a', '#d97706', '#9333ea'];

export function openJourneyDialog(dialog: HTMLDialogElement, packet: PacketDetail): void {
  const layers = packet.layers;
  const steps = journeySteps(layers);
  const weights = layerWeights(layers);
  const reduced = typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
  let index = 0;
  let timer: number | undefined;

  const stop = () => { if (timer !== undefined) { window.clearInterval(timer); timer = undefined; } };

  const draw = () => {
    const step = steps[index];
    const innerFirst = [...layers].reverse(); // innermost first
    const boxes = innerFirst.map((layer, i) => ({ layer, depth: i, color: COLORS[(layers.length - 1 - i) % COLORS.length], weight: weights[layers.length - 1 - i] }));
    const visible = boxes.filter((b) => b.depth < step.shown);
    const row = [...visible].reverse() // outer layers on the left
      .map((b) => `<div class="journey-box ${step.layer !== null && layers.indexOf(b.layer) === step.layer ? 'fresh' : ''}" style="flex:${b.weight};background:${b.color}" title="${escapeHtml(b.layer.summary)}"><strong>${escapeHtml(b.layer.displayName)}</strong><small>${b.layer.headerLength} B</small></div>`).join('');
    const where = step.phase === 'send' ? t('journey.sender') : step.phase === 'wire' ? t('journey.wire') : t('journey.receiver');
    const what = step.layer === null
      ? t('journey.onWire')
      : step.phase === 'send'
        ? t('journey.adds', { name: layers[step.layer].displayName })
        : t('journey.removes', { name: layers[step.layer].displayName });
    dialog.innerHTML = `<form method="dialog" class="journey-dialog">
      <h2>${escapeHtml(t('journey.title'))}</h2>
      <p class="muted">${escapeHtml(t('journey.help'))}</p>
      <div class="journey-stage phase-${step.phase}" aria-live="polite">
        <div class="journey-where"><strong>${escapeHtml(where)}</strong> · ${escapeHtml(what)}</div>
        <div class="journey-row">${row}</div>
        ${step.phase === 'wire' ? `<div class="journey-wire" aria-hidden="true"></div>` : ''}
        <div class="muted">${index + 1} / ${steps.length}</div>
      </div>
      <div class="dialog-actions">
        <button type="button" class="ghost" data-prev ${index === 0 ? 'disabled' : ''}>${escapeHtml(t('tour.back'))}</button>
        <button type="button" class="ghost" data-play>${escapeHtml(timer === undefined ? t('journey.play') : t('journey.pause'))}</button>
        <button type="button" class="ghost" data-next ${index === steps.length - 1 ? 'disabled' : ''}>${escapeHtml(t('tour.next'))}</button>
        <span class="spacer"></span>
        <button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button>
      </div>
    </form>`;
    dialog.querySelector('[data-prev]')!.addEventListener('click', () => { stop(); index = Math.max(0, index - 1); draw(); });
    dialog.querySelector('[data-next]')!.addEventListener('click', () => { stop(); index = Math.min(steps.length - 1, index + 1); draw(); });
    dialog.querySelector('[data-play]')!.addEventListener('click', () => {
      if (timer !== undefined) { stop(); draw(); return; }
      if (index >= steps.length - 1) index = 0;
      timer = window.setInterval(() => {
        if (index >= steps.length - 1) { stop(); draw(); return; }
        index++;
        draw();
      }, reduced ? 2000 : 1100);
      draw();
    });
  };

  if (steps.length === 0) return;
  dialog.addEventListener('close', stop, { once: true });
  draw();
  if (!dialog.open) dialog.showModal();
}
