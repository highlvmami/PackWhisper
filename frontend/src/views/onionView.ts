// C2 — packet onion: the layers of one packet as nested coloured boxes (Ethernet → IP →
// TCP/UDP → application), every field with its value and a short explanation.
// C9 — hex view of the same bytes. Both directions are linked: selecting a field highlights
// its bytes, clicking a byte selects the field it belongs to.
import { t } from '../i18n';
import { escapeHtml, notesPrefix } from '../format';
import { explain, explainField } from '../explain';
import { allFields, decodeBase64, fieldAtOffset, fieldId, layerAtOffset, type FieldRef } from '../onion';
import type { PacketDetail, ProtocolField, ProtocolLayer } from '../types';

export interface OnionHandlers {
  onField(ref: FieldRef, layer: ProtocolLayer): void;
  onLayer(layer: ProtocolLayer): void;
}

export class OnionView {
  private packet: PacketDetail | null = null;
  private notes: string[] = [];
  private bytes: Uint8Array = new Uint8Array(0);
  private byteEls: HTMLElement[] = [];
  private selectedField: FieldRef | null = null;
  private readonly onion: HTMLElement;
  private readonly hex: HTMLElement;
  private readonly head: HTMLElement;

  constructor(host: HTMLElement, private readonly handlers: OnionHandlers) {
    host.classList.add('onion-view');
    host.innerHTML = `<div class="ov-head"></div><div class="ov-body"><div class="onion"></div><div class="hexview" tabindex="0"></div></div>`;
    this.head = host.querySelector('.ov-head')!;
    this.onion = host.querySelector('.onion')!;
    this.hex = host.querySelector('.hexview')!;

    this.onion.addEventListener('click', (e) => {
      const target = e.target as HTMLElement;
      const fieldEl = target.closest<HTMLElement>('[data-field]');
      if (fieldEl) {
        const ref = this.refById(fieldEl.dataset.field!);
        if (ref) this.selectField(ref, true);
        return;
      }
      const layerEl = target.closest<HTMLElement>('[data-layer-head]');
      if (layerEl && this.packet) {
        const layer = this.packet.layers[Number(layerEl.dataset.layerHead)];
        this.highlight(layer.offset, layer.headerLength, null);
        this.handlers.onLayer(layer);
      }
    });
    this.hex.addEventListener('click', (e) => {
      const el = (e.target as HTMLElement).closest<HTMLElement>('[data-o]');
      if (!el || !this.packet) return;
      const ref = fieldAtOffset(this.packet.layers, Number(el.dataset.o));
      if (ref) this.selectField(ref, true, true);
    });
    this.hex.addEventListener('mouseover', (e) => {
      const el = (e.target as HTMLElement).closest<HTMLElement>('[data-o]');
      if (!el || !this.packet || el.title) return;
      const ref = fieldAtOffset(this.packet.layers, Number(el.dataset.o));
      el.title = ref ? fieldLabel(ref.field.key) : '';
    });
    this.show(null);
  }

  show(packet: PacketDetail | null, notes: string[] = []): void {
    this.packet = packet;
    this.notes = notes;
    this.selectedField = null;
    this.render();
  }

  retranslate(): void {
    this.render();
  }

  private refById(id: string): FieldRef | null {
    return this.packet ? allFields(this.packet.layers).find((r) => fieldId(r) === id) ?? null : null;
  }

  private selectField(ref: FieldRef, notify: boolean, scrollOnion = false): void {
    if (!this.packet) return;
    this.selectedField = ref;
    this.onion.querySelectorAll('.field.selected').forEach((el) => el.classList.remove('selected'));
    const el = this.onion.querySelector<HTMLElement>(`[data-field="${fieldId(ref)}"]`);
    el?.classList.add('selected');
    if (scrollOnion) el?.scrollIntoView({ block: 'nearest' });
    this.highlight(ref.field.offset, ref.field.length, ref.field.bitMask ?? null);
    if (notify) this.handlers.onField(ref, this.packet.layers[ref.layerIndex]);
  }

  private highlight(offset: number, length: number, bitMask: number | null): void {
    for (const el of this.hex.querySelectorAll('.sel')) el.classList.remove('sel');
    for (let i = offset; i < offset + length && i < this.byteEls.length; i++) {
      this.byteEls[i]?.classList.add('sel');
      this.hex.querySelector(`[data-a="${i}"]`)?.classList.add('sel');
    }
    this.byteEls[offset]?.scrollIntoView({ block: 'nearest' });
    this.hex.dataset.mask = bitMask !== null ? `0x${bitMask.toString(16)}` : '';
  }

  private render(): void {
    const p = this.packet;
    if (!p) {
      this.head.innerHTML = '';
      this.onion.innerHTML = `<div class="empty">${escapeHtml(t('onion.pickPacket'))}</div>`;
      this.hex.innerHTML = '';
      this.byteEls = [];
      return;
    }
    this.head.innerHTML = `<strong>${escapeHtml(t('detail.title', { n: p.n }))}</strong>
      <span class="muted">${escapeHtml(t('detail.bytes', { captured: p.capturedLength, original: p.originalLength }))}</span>
      ${this.notes.length ? `<span class="warn">${escapeHtml(notesPrefix(this.notes, (k) => t(k)))}</span>` : ''}
      <span class="muted ov-hint">${escapeHtml(t('onion.hint'))}</span>`;
    this.onion.innerHTML = renderLayers(p.layers, 0);
    this.bytes = decodeBase64(p.bytesBase64);
    this.renderHex(p.layers);
    if (this.selectedField) this.selectField(this.selectedField, false);
  }

  private renderHex(layers: readonly ProtocolLayer[]): void {
    const b = this.bytes;
    let html = '';
    for (let offset = 0; offset < b.length; offset += 16) {
      let hex = '';
      let ascii = '';
      for (let i = offset; i < Math.min(offset + 16, b.length); i++) {
        const layer = layerAtOffset(layers, i);
        const cls = `l${layer < 0 ? 'x' : layer % 6}`;
        hex += `<span class="hb ${cls}" data-o="${i}">${b[i].toString(16).padStart(2, '0')}</span>`;
        const ch = b[i] >= 0x20 && b[i] < 0x7f ? String.fromCharCode(b[i]) : '.';
        ascii += `<span class="ha ${cls}" data-a="${i}">${escapeHtml(ch)}</span>`;
      }
      html += `<div class="hex-row"><span class="ho">${offset.toString(16).padStart(4, '0')}</span><span class="hx">${hex}</span><span class="hs">${ascii}</span></div>`;
    }
    this.hex.innerHTML = html || `<div class="empty">${escapeHtml(t('onion.noBytes'))}</div>`;
    this.byteEls = Array.from(this.hex.querySelectorAll<HTMLElement>('[data-o]'));
  }
}

/** Nested boxes: each layer's box contains the next layer. */
function renderLayers(layers: readonly ProtocolLayer[], index: number): string {
  const layer = layers[index];
  if (!layer) return '';
  const info = explain('protocols', layer.protocolId);
  const fields = layer.fields.map((f, i) => renderField(f, index, [i], layer.protocolId)).join('');
  return `<section class="onion-layer l${index % 6}">
    <header data-layer-head="${index}">
      <strong>${escapeHtml(layer.displayName)}</strong>
      <span class="muted">${escapeHtml(layer.summary)}</span>
      ${info ? `<span class="kurose" title="${escapeHtml(info.text)}">${escapeHtml(t('explain.kurose', { section: info.kurose }))}</span>` : ''}
    </header>
    <div class="onion-fields">${fields}</div>
    ${renderLayers(layers, index + 1)}
  </section>`;
}

function renderField(field: ProtocolField, layerIndex: number, path: number[], protocolId: string): string {
  const info = explainField(field.key);
  const children = field.children?.length
    ? `<div class="field-children">${field.children.map((c, i) => renderField(c, layerIndex, [...path, i], protocolId)).join('')}</div>`
    : '';
  return `<div class="field" data-field="${layerIndex}:${path.join('.')}">
      <span class="field-key" title="${escapeHtml(field.key)}">${escapeHtml(fieldLabel(field.key))}</span>
      <span class="field-value">${escapeHtml(field.value)}</span>
      ${info ? `<span class="field-help">${escapeHtml(info.text)} <span class="kurose">${escapeHtml(t('explain.kurose', { section: info.kurose }))}</span></span>` : ''}
    </div>${children}`;
}

/** Field labels: i18n key `fields.<key>` if present, otherwise the technical key itself. */
export function fieldLabel(key: string): string {
  const label = t(`fields.${key}`);
  return label === `fields.${key}` ? key : label;
}
