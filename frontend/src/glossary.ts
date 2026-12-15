// E4 — glossary: terms in explanations get a short hint on hover and open the glossary when clicked.
import { api } from './api';
import { escapeHtml } from './format';
import { contentLanguage } from './i18n';
import type { GlossaryTerm, LocalText } from './learnTypes';

let terms: GlossaryTerm[] = [];
let matcher: RegExp | null = null;
let byAlias = new Map<string, GlossaryTerm>();

export const pick = (x: LocalText | undefined): string => (x ? ((contentLanguage() === 'en' ? x.en : x.tr) || x.tr || x.en) : '');

export function setGlossary(list: GlossaryTerm[]): void {
  terms = list;
  byAlias = new Map();
  for (const term of list) for (const alias of term.aliases ?? []) byAlias.set(alias, term);
  const aliases = [...byAlias.keys()].sort((a, b) => b.length - a.length).map((a) => a.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
  // Whole words only; abbreviations are matched as written (SYN, not syn), longer phrases first.
  matcher = aliases.length ? new RegExp(`(?<![\\p{L}\\p{N}_-])(?:${aliases.join('|')})(?![\\p{L}\\p{N}_-])`, 'gu') : null;
}

export async function loadGlossary(): Promise<GlossaryTerm[]> {
  try { setGlossary(await api.learnGlossary()); } catch { /* the app works without hints */ }
  return terms;
}

export const glossaryTerms = (): GlossaryTerm[] => terms;

/** Escapes `text` and marks the first mention of each known term. Safe to put in innerHTML. */
export function termHtml(text: string): string {
  if (!matcher || !text) return escapeHtml(text);
  const seen = new Set<string>();
  let out = '';
  let last = 0;
  matcher.lastIndex = 0;
  for (let m = matcher.exec(text); m; m = matcher.exec(text)) {
    const term = byAlias.get(m[0]);
    if (!term || seen.has(term.id)) continue;
    seen.add(term.id);
    out += escapeHtml(text.slice(last, m.index));
    out += `<abbr class="term" tabindex="0" data-term="${escapeHtml(term.id)}" title="${escapeHtml(pick(term.short))}">${escapeHtml(m[0])}</abbr>`;
    last = m.index + m[0].length;
  }
  return out + escapeHtml(text.slice(last));
}
