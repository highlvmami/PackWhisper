// E1 — "Bu ne demek?" content lookup. The texts live in content/explain/<lang>.json.
import tr from '@explain/tr.json';
import en from '@explain/en.json';
import { contentLanguage } from './i18n';

export interface Explanation {
  title: string;
  text: string;
  why: string;
  kurose: string;
}

type Section = 'protocols' | 'fields' | 'events' | 'notes' | 'connection';
type ExplainFile = Record<Section, Record<string, Explanation>>;

const files: Record<'tr' | 'en', ExplainFile> = { tr: tr as unknown as ExplainFile, en: en as unknown as ExplainFile };

export function explain(section: Section, key: string): Explanation | null {
  const lang = contentLanguage();
  return files[lang][section]?.[key] ?? files.tr[section]?.[key] ?? null;
}

/** Field keys fall back to their parent: "tcp.flags.syn" → "tcp.flags" → protocol "tcp". */
export function explainField(key: string, protocolId?: string): Explanation | null {
  let k = key;
  while (k) {
    const hit = explain('fields', k);
    if (hit) return hit;
    const dot = k.lastIndexOf('.');
    if (dot < 0) break;
    k = k.slice(0, dot);
  }
  return protocolId ? explain('protocols', protocolId) : null;
}

/** "tcp.dupAck#2" → notes entry "tcp.dupAck". */
export function explainNote(note: string): Explanation | null {
  return explain('notes', note.split('#')[0]);
}

/** Keys of a section (tests use it to check both languages are complete). */
export function explainKeys(lang: 'tr' | 'en', section: Section): string[] {
  return Object.keys(files[lang][section] ?? {});
}
