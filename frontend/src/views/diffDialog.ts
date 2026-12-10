// Packet comparison dialog: differing fields first, equal ones behind a switch.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { diffPackets } from '../packetDiff';
import type { PacketDetail } from '../types';

export function openDiffDialog(dialog: HTMLDialogElement, a: PacketDetail, b: PacketDetail): void {
  const diff = diffPackets(a, b);
  let showSame = false;
  const render = () => {
    const rows = diff.rows.filter((r) => showSame || !r.same);
    dialog.innerHTML = `
      <form method="dialog" class="diff-dialog">
        <h2>${escapeHtml(t('diff.title', { a: a.n, b: b.n }))}</h2>
        <p class="muted">${escapeHtml(t('diff.summary', { fields: diff.differing, bytes: diff.bytesDiffering, lengthA: diff.lengthA, lengthB: diff.lengthB }))}</p>
        <label class="check"><input type="checkbox" data-same ${showSame ? 'checked' : ''} /> ${escapeHtml(t('diff.showSame'))}</label>
        <div class="diff-scroll"><table class="an-table"><thead><tr><th>${escapeHtml(t('diff.field'))}</th><th>#${a.n}</th><th>#${b.n}</th></tr></thead><tbody>${rows.map((r) =>
          `<tr class="${r.same ? '' : 'diff-changed'}"><td>${escapeHtml(`${r.layer}: ${r.key}`)}</td><td>${r.a === null ? '<span class="muted">-</span>' : escapeHtml(r.a)}</td><td>${r.b === null ? '<span class="muted">-</span>' : escapeHtml(r.b)}</td></tr>`).join('')
          || `<tr><td colspan="3" class="muted">${escapeHtml(t('diff.identical'))}</td></tr>`}</tbody></table></div>
        <div class="dialog-actions"><span class="spacer"></span><button value="close">${escapeHtml(t('detail.close'))}</button></div>
      </form>`;
    dialog.querySelector<HTMLInputElement>('[data-same]')!.addEventListener('change', (e) => { showSame = (e.target as HTMLInputElement).checked; render(); });
  };
  render();
  if (!dialog.open) dialog.showModal();
}
