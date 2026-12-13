// P6 — "Follow stream": the payload of one connection in order, client text and server text in
// different colours. The bytes come from memory only and are shown on screen, nothing is saved (H3).
import { api } from '../api';
import { asciiView, decodeBase64, hexDump, utf8View } from '../analysisFormat';
import type { FollowedStream } from '../analysisTypes';
import { escapeHtml, formatBytes } from '../format';
import { t } from '../i18n';
import { saveBlob } from '../exportImage';

type Mode = 'ascii' | 'utf8' | 'hex';
type Show = 'both' | 'client' | 'server';

export async function openFollowStream(dialog: HTMLDialogElement, connection: string, title: string): Promise<void> {
  let stream: FollowedStream;
  try {
    const keys = await api.tlsKeys().catch(() => ({ secrets: 0 }));
    stream = await api.followStream(connection, keys.secrets > 0);
  } catch {
    dialog.innerHTML = `<form method="dialog"><h2>${escapeHtml(t('stream.title'))}</h2><p>${escapeHtml(t('stream.failed'))}</p><menu><button>${escapeHtml(t('stream.close'))}</button></menu></form>`;
    dialog.showModal();
    return;
  }
  const chunks = stream.chunks.map((c) => ({ ...c, bytes: decodeBase64(c.data) }));
  let mode: Mode = 'ascii';
  let show: Show = 'both';

  const text = (bytes: Uint8Array) => (mode === 'ascii' ? asciiView(bytes) : mode === 'utf8' ? utf8View(bytes) : hexDump(bytes));

  const render = () => {
    const body = chunks
      .filter((c) => show === 'both' || (show === 'client') === c.fromClient)
      .map((c) => `<pre class="stream-chunk ${c.fromClient ? 'from-client' : 'from-server'}" title="${escapeHtml(t('stream.packet', { n: c.packet }))}">${escapeHtml(text(c.bytes))}</pre>`).join('');
    dialog.innerHTML = `<form method="dialog" class="stream-dialog">
      <h2>${escapeHtml(t('stream.title'))}</h2>
      <p class="muted">${escapeHtml(title)} · <span class="stream-legend client">${escapeHtml(t('stream.client'))} ${formatBytes(stream.clientBytes)}</span> · <span class="stream-legend server">${escapeHtml(t('stream.server'))} ${formatBytes(stream.serverBytes)}</span>
        ${stream.decrypted ? ` · <strong>${escapeHtml(t('stream.decrypted'))}</strong>` : ''}
        ${stream.retransmitted ? ` · ${escapeHtml(t('stream.retransmitted', { count: stream.retransmitted }))}` : ''}</p>
      <div class="an-tools">
        <label>${escapeHtml(t('stream.show'))} <select data-show>${(['both', 'client', 'server'] as const).map((s) => `<option value="${s}" ${s === show ? 'selected' : ''}>${escapeHtml(t(`stream.show_${s}`))}</option>`).join('')}</select></label>
        <label>${escapeHtml(t('stream.as'))} <select data-mode>${(['ascii', 'utf8', 'hex'] as const).map((m) => `<option value="${m}" ${m === mode ? 'selected' : ''}>${escapeHtml(t(`stream.mode_${m}`))}</option>`).join('')}</select></label>
      </div>
      <div class="stream-body">${body || `<div class="empty">${escapeHtml(t('stream.empty'))}</div>`}</div>
      ${stream.truncated ? `<p class="muted">${escapeHtml(t('stream.truncated'))}</p>` : ''}
      <p class="muted">${escapeHtml(t('stream.privacy'))}</p>
      <menu><button type="button" class="ghost" data-copy>${escapeHtml(t('stream.copy'))}</button><button type="button" class="ghost" data-save>${escapeHtml(t('stream.save'))}</button><button value="close">${escapeHtml(t('stream.close'))}</button></menu>
    </form>`;
    dialog.querySelector<HTMLSelectElement>('[data-show]')!.addEventListener('change', (e) => { show = (e.target as HTMLSelectElement).value as Show; render(); });
    dialog.querySelector<HTMLSelectElement>('[data-mode]')!.addEventListener('change', (e) => { mode = (e.target as HTMLSelectElement).value as Mode; render(); });
    dialog.querySelector('[data-copy]')!.addEventListener('click', () => void navigator.clipboard?.writeText(visibleText()));
    dialog.querySelector('[data-save]')!.addEventListener('click', () => {
      // An explicit user action: the file holds what the screen shows.
      saveBlob(new Blob([visibleText()], { type: 'text/plain' }), `stream-${connection.replace(/[^\w.-]+/g, '_')}.txt`);
    });
  };
  const visibleText = () => chunks.filter((c) => show === 'both' || (show === 'client') === c.fromClient).map((c) => text(c.bytes)).join('\n');
  render();
  dialog.showModal();
}
