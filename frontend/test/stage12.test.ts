import { beforeEach, describe, expect, it } from 'vitest';
import { setGlossary, termHtml } from '../src/glossary';
import { answerQuestion, quizSummary, type QuizRun } from '../src/views/learnView';
import type { GlossaryTerm, QuizQuestion } from '../src/learnTypes';
import tr from '../../content/i18n/tr.json';
import en from '../../content/i18n/en.json';

const term = (id: string, aliases: string[]): GlossaryTerm => ({ id, term: { tr: id, en: id }, short: { tr: `kısa ${id}`, en: `short ${id}` }, long: { tr: 'uzun', en: 'long' }, aliases });

describe('glossary hints', () => {
  beforeEach(() => setGlossary([term('syn', ['SYN']), term('ack', ['ACK']), term('hol', ['head-of-line blocking'])]));

  it('marks the first mention of each term only', () => {
    const html = termHtml('SYN, SYN-ACK and ACK; later SYN again.');
    expect(html.match(/data-term="syn"/g)?.length).toBe(1);
    expect(html.match(/data-term="ack"/g)?.length).toBe(1);
  });

  it('matches whole words, not parts of other words', () => {
    expect(termHtml('BACKUP and SYNC')).not.toContain('<abbr');
  });

  it('escapes the text around the hints', () => {
    const html = termHtml('<b>SYN</b> & more');
    expect(html).toContain('&lt;b&gt;');
    expect(html).toContain('&amp; more');
    expect(html).not.toContain('<b>');
  });

  it('finds multi-word phrases', () => {
    expect(termHtml('This is head-of-line blocking.')).toContain('data-term="hol"');
  });

  it('leaves text alone when no glossary is loaded', () => {
    setGlossary([]);
    expect(termHtml('SYN <x>')).toBe('SYN &lt;x&gt;');
  });
});

describe('quiz answering', () => {
  const q = (answer: number): QuizQuestion => ({ id: 'q', topic: 'tcp', question: { tr: 's', en: 'q' }, options: [{ tr: 'a', en: 'a' }, { tr: 'b', en: 'b' }], answer, explanation: { tr: 'e', en: 'e' } });

  it('counts a right answer once and ignores a second tap', () => {
    const run: QuizRun = { questions: [q(1)], index: 0, correct: 0, chosen: null };
    expect(answerQuestion(run, 1)).toBe(true);
    expect(answerQuestion(run, 0)).toBeNull();
    expect(quizSummary(run)).toEqual({ total: 1, correct: 1 });
  });

  it('does not count a wrong answer', () => {
    const run: QuizRun = { questions: [q(0)], index: 0, correct: 0, chosen: null };
    expect(answerQuestion(run, 1)).toBe(false);
    expect(run.correct).toBe(0);
  });
});

describe('learn texts', () => {
  const keys = (o: unknown, p = ''): string[] => Object.entries(o as Record<string, unknown>).flatMap(([k, v]) => (typeof v === 'object' && v !== null ? keys(v, `${p}${k}.`) : [`${p}${k}`]));
  it('are the same in both languages', () => {
    expect(keys((tr as Record<string, unknown>).learn).sort()).toEqual(keys((en as Record<string, unknown>).learn).sort());
  });
});
