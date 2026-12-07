// E1 — "Bu ne demek?" panel (right side): a short explanation of whatever is selected,
// why it matters and where to read more in Kurose & Ross. Texts come from content/explain.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { explain, explainField, explainNote, type Explanation } from '../explain';
import type { Arrow } from '../arrows';
import type { ConnectionInfo, PacketRow, ProtocolField, ProtocolLayer } from '../types';

export type ExplainSubject =
  | { kind: 'packet'; row: Pick<PacketRow, 'proto' | 'notes'>; layers?: readonly ProtocolLayer[] }
  | { kind: 'field'; field: ProtocolField; layer: ProtocolLayer }
  | { kind: 'layer'; layer: ProtocolLayer }
  | { kind: 'arrow'; arrow: Arrow }
  | { kind: 'connection'; connection: ConnectionInfo };

export function renderExplainPanel(host: HTMLElement, subject: ExplainSubject | null): void {
  const cards = subject ? explanationsFor(subject) : [];
  host.innerHTML = `
    <h2>${escapeHtml(t('explain.title'))}</h2>
    ${cards.length === 0 ? `<p class="muted">${escapeHtml(t('explain.empty'))}</p>` : cards.map(card).join('')}
    <section class="progress-box">
      <h3>${escapeHtml(t('explain.progressTitle'))}</h3>
      <p class="muted">${escapeHtml(t('explain.progressSoon'))}</p>
    </section>`;
}

function card(e: Explanation): string {
  return `<article class="explain-card">
    <h3>${escapeHtml(e.title)}</h3>
    <p>${escapeHtml(e.text)}</p>
    <p class="why"><strong>${escapeHtml(t('explain.why'))}</strong> ${escapeHtml(e.why)}</p>
    <p class="kurose">${escapeHtml(t('explain.kurose', { section: e.kurose }))}</p>
  </article>`;
}

export function explanationsFor(subject: ExplainSubject): Explanation[] {
  const out: (Explanation | null)[] = [];
  switch (subject.kind) {
    case 'packet': {
      for (const note of subject.row.notes ?? []) out.push(explainNote(note));
      const top = subject.layers?.length ? subject.layers[subject.layers.length - 1].protocolId : subject.row.proto.toLowerCase();
      out.push(explain('protocols', top));
      break;
    }
    case 'field':
      out.push(explainField(subject.field.key, subject.layer.protocolId));
      break;
    case 'layer':
      out.push(explain('protocols', subject.layer.protocolId));
      break;
    case 'arrow':
      for (const kind of subject.arrow.kinds) if (kind !== 'RttSample') out.push(explain('events', kind));
      break;
    case 'connection':
      out.push(explain('connection', subject.connection.transport === 'tcp' ? 'tcp' : 'udp'));
      for (const p of subject.connection.protocols) if (p !== subject.connection.transport) out.push(explain('protocols', p));
      break;
  }
  const seen = new Set<string>();
  return out.filter((e): e is Explanation => !!e && !seen.has(e.title) && !!seen.add(e.title));
}
