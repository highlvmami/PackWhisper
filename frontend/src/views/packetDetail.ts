// Packet detail drawer: the decoded layers and their fields. This is the seed of the
// "packet onion" (C2) and the hex view (C9) that stage 4 turns into the full visual.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import type { PacketDetail, ProtocolField } from '../types';

export function renderPacketDetail(host: HTMLElement, packet: PacketDetail, onClose: () => void): void {
  const layers = packet.layers
    .map(
      (layer, index) => `
      <details class="layer layer-${escapeHtml(layer.protocolId)}" ${index === packet.layers.length - 1 || index > 0 ? 'open' : ''}>
        <summary><strong>${escapeHtml(layer.displayName)}</strong> <span class="muted">${escapeHtml(layer.summary)}</span></summary>
        <ul>${layer.fields.map(renderField).join('')}</ul>
      </details>`,
    )
    .join('');

  host.innerHTML = `
    <div class="detail-head">
      <h2>${escapeHtml(t('detail.title', { n: packet.n }))}</h2>
      <span class="muted">${escapeHtml(t('detail.bytes', { captured: packet.capturedLength, original: packet.originalLength }))}</span>
      <button class="ghost close" type="button">${escapeHtml(t('detail.close'))}</button>
    </div>
    <div class="layers">${layers}</div>
    <pre class="hex">${escapeHtml(hexDump(packet.bytesBase64))}</pre>`;
  host.hidden = false;
  host.querySelector<HTMLButtonElement>('.close')!.onclick = onClose;
}

function renderField(field: ProtocolField): string {
  const children = field.children?.length ? `<ul>${field.children.map(renderField).join('')}</ul>` : '';
  return `<li><span class="field-key" title="${escapeHtml(field.key)}">${escapeHtml(fieldName(field.key))}</span>: <span class="field-value">${escapeHtml(field.value)}</span>${children}</li>`;
}

/** Field labels: i18n key `fields.<key>` if present, otherwise the technical key itself. */
function fieldName(key: string): string {
  const label = t(`fields.${key}`);
  return label === `fields.${key}` ? key : label;
}

/** Classic 16-bytes-per-line hex dump with ASCII column. */
export function hexDump(base64: string): string {
  const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
  const lines: string[] = [];
  for (let offset = 0; offset < bytes.length; offset += 16) {
    const chunk = bytes.subarray(offset, offset + 16);
    const hex = Array.from(chunk, (b) => b.toString(16).padStart(2, '0')).join(' ');
    const ascii = Array.from(chunk, (b) => (b >= 0x20 && b < 0x7f ? String.fromCharCode(b) : '.')).join('');
    lines.push(`${offset.toString(16).padStart(4, '0')}  ${hex.padEnd(47)}  ${ascii}`);
  }
  return lines.join('\n');
}
