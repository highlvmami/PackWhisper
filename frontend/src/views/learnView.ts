// Stage 12 — learning mode: guided lessons checked against real traffic (E2), quiz (E3) and glossary (E4).
// Nothing here is scored or saved: no points, badges or progress files.
import { api } from '../api';
import { escapeHtml } from '../format';
import { countMatches, filterForTerm } from '../glossaryFilters';
import type { PacketRow } from '../types';
import { glossaryTerms, loadGlossary, pick, termHtml } from '../glossary';
import { t } from '../i18n';
import type { Lesson, LessonStep, Position, QuizQuestion } from '../learnTypes';

export const LEARN_TABS = ['lessons', 'quiz', 'glossary'] as const;
export type LearnTab = (typeof LEARN_TABS)[number];

/** Poll interval while a lesson step waits for traffic. */
const POLL_MS = 1500;

export interface QuizRun { questions: QuizQuestion[]; index: number; correct: number; chosen: number | null }

export const quizSummary = (run: QuizRun): { total: number; correct: number } => ({ total: run.questions.length, correct: run.correct });

/** Pure quiz step: records the answer once and returns whether it was right. */
export function answerQuestion(run: QuizRun, option: number): boolean | null {
  if (run.chosen !== null) return null;
  run.chosen = option;
  const right = option === run.questions[run.index]?.answer;
  if (right) run.correct++;
  return right;
}

export class LearnView {
  private tab: LearnTab = 'lessons';
  private lessons: Lesson[] = [];
  private lesson: Lesson | null = null;
  private step = 0;
  private done = new Set<number>();
  private start: Position = { session: null, sequence: 0 };
  private timer: number | undefined;
  private quizTopics: string[] = [];
  private quiz: QuizRun | null = null;
  private quizTopic = '';
  private quizCount = 10;
  private quizCapture = true;
  private search = '';
  private focusTerm: string | null = null;
  private started = false;
  private error = '';

  /** Lets a glossary term jump to the packets of the open capture that carry it. */
  capture: { rows(): readonly PacketRow[]; context(row: PacketRow): { app: string | null; bookmarked: boolean }; show(filter: string): void } | null = null;

  constructor(private readonly host: HTMLElement, private readonly go: (mode: 'lab' | 'tools') => void) {}

  async show(): Promise<void> {
    if (!this.started) {
      this.started = true;
      try {
        [this.lessons, this.quizTopics] = await Promise.all([api.learnLessons(), api.learnTopics(), loadGlossary()]).then(([l, q]) => [l, q]);
      } catch { this.error = t('learn.loadFailed'); }
    }
    this.render();
    this.poll();
  }

  hide(): void { this.stopPolling(); }

  retranslate(): void { if (this.started) this.render(); }

  /** Opens the glossary at one term (clicking a hint anywhere in the app). */
  showTerm(id: string): void { this.tab = 'glossary'; this.focusTerm = id; this.search = ''; this.render(); }

  private render(): void {
    this.host.innerHTML = `<aside class="lab-side learn-side">
      <h2>${escapeHtml(t('learn.title'))}</h2>
      <nav class="tool-tabs" role="tablist">${LEARN_TABS.map((k) => `<button type="button" role="tab" data-tab="${k}" class="${k === this.tab ? 'active' : ''}" aria-selected="${k === this.tab}">${escapeHtml(t(`learn.tabs.${k}`))}</button>`).join('')}</nav>
      ${this.side()}
    </aside>
    <section class="lab-main learn-main">${this.error ? `<p class="tool-error">${escapeHtml(this.error)}</p>` : this.main()}</section>`;
    this.host.querySelectorAll<HTMLButtonElement>('[data-tab]').forEach((b) => b.addEventListener('click', () => {
      this.tab = b.dataset.tab as LearnTab;
      this.stopPolling();
      this.render();
      this.poll();
    }));
    this.bind();
    if (this.focusTerm) {
      this.host.querySelector(`[data-entry="${CSS.escape(this.focusTerm)}"]`)?.scrollIntoView({ block: 'center' });
      this.focusTerm = null;
    }
  }

  // ----- side panels -----

  private side(): string {
    if (this.tab === 'lessons') {
      return `<ol class="lesson-list">${this.lessons.map((l) => `<li><button type="button" data-lesson="${escapeHtml(l.id)}" class="${l.id === this.lesson?.id ? 'active' : ''}">
        <b>${escapeHtml(pick(l.title))}</b><span class="muted">${escapeHtml(pick(l.summary))}</span></button></li>`).join('')}</ol>`;
    }
    if (this.tab === 'quiz') {
      return `<label class="lab-field lab-wide"><span>${escapeHtml(t('learn.quiz.topic'))}</span><select data-quiz-topic>
          <option value="">${escapeHtml(t('learn.quiz.allTopics'))}</option>${this.quizTopics.map((x) => `<option value="${escapeHtml(x)}" ${x === this.quizTopic ? 'selected' : ''}>${escapeHtml(t(`learn.quiz.topics.${x}`))}</option>`).join('')}</select></label>
        <label class="lab-field"><span>${escapeHtml(t('learn.quiz.count'))}</span><input type="number" min="3" max="30" value="${this.quizCount}" data-quiz-count /></label>
        <label class="lab-field lab-check-field"><span>${escapeHtml(t('learn.quiz.capture'))}</span><input type="checkbox" data-quiz-capture ${this.quizCapture ? 'checked' : ''} /></label>
        <div class="tool-form"><button type="button" class="primary" data-quiz-start>${escapeHtml(t('learn.quiz.start'))}</button></div>
        <p class="muted lab-note">${escapeHtml(t('learn.quiz.about'))}</p>`;
    }
    return `<label class="lab-field lab-wide"><span>${escapeHtml(t('learn.glossary.search'))}</span><input type="search" data-search value="${escapeHtml(this.search)}" /></label>
      <p class="muted lab-note">${escapeHtml(t('learn.glossary.about'))}</p>`;
  }

  // ----- main area -----

  private main(): string {
    if (this.tab === 'lessons') return this.lesson ? this.lessonHtml(this.lesson) : `<p class="muted">${escapeHtml(t('learn.lessons.pick'))}</p>`;
    if (this.tab === 'quiz') return this.quizHtml();
    return this.glossaryHtml();
  }

  private lessonHtml(l: Lesson): string {
    const s = l.steps[this.step]!;
    const waiting = !!s.watch?.length && !this.done.has(this.step);
    const last = this.step === l.steps.length - 1;
    return `<h3>${escapeHtml(pick(l.title))}</h3>
      ${l.kurose ? `<p class="muted">${escapeHtml(t('explain.kurose', { section: l.kurose }))}</p>` : ''}
      <ol class="lesson-steps">${l.steps.map((_, i) => `<li class="${i === this.step ? 'current' : ''} ${this.done.has(i) ? 'done' : ''}"><button type="button" data-goto="${i}" aria-label="${escapeHtml(t('learn.lessons.step', { n: i + 1 }))}">${this.done.has(i) ? '✓' : i + 1}</button></li>`).join('')}</ol>
      <div class="lesson-card">
        <p>${termHtml(pick(s.text))}</p>
        ${s.hint ? `<p class="muted">${termHtml(pick(s.hint))}</p>` : ''}
        ${s.watch?.length ? `<p class="lesson-wait ${waiting ? '' : 'ok'}">${escapeHtml(waiting ? t('learn.lessons.waiting') : t('learn.lessons.seen'))}</p>` : ''}
      </div>
      <div class="lesson-actions">
        <button type="button" data-prev ${this.step === 0 ? 'disabled' : ''}>${escapeHtml(t('learn.lessons.prev'))}</button>
        ${s.go ? `<button type="button" data-go="${s.go}">${escapeHtml(t(`learn.lessons.go.${s.go}`))}</button>` : ''}
        ${waiting ? `<button type="button" data-search-open>${escapeHtml(t('learn.lessons.searchOpen'))}</button>` : ''}
        <button type="button" class="primary" data-next ${last ? 'disabled' : ''}>${escapeHtml(waiting ? t('learn.lessons.skip') : t('learn.lessons.next'))}</button>
      </div>
      ${last ? `<p class="muted lab-note">${escapeHtml(t('learn.lessons.end'))}</p>` : ''}`;
  }

  private quizHtml(): string {
    const run = this.quiz;
    if (!run) return `<p class="muted">${escapeHtml(t('learn.quiz.pick'))}</p>`;
    if (run.questions.length === 0) return `<p class="muted">${escapeHtml(t('learn.quiz.none'))}</p>`;
    if (run.index >= run.questions.length) {
      const { total, correct } = quizSummary(run);
      return `<h3>${escapeHtml(t('learn.quiz.finished'))}</h3><p>${escapeHtml(t('learn.quiz.result', { correct, total }))}</p>
        <button type="button" class="primary" data-quiz-start>${escapeHtml(t('learn.quiz.again'))}</button>`;
    }
    const q = run.questions[run.index]!;
    const answered = run.chosen !== null;
    return `<p class="muted">${escapeHtml(t('learn.quiz.progress', { n: run.index + 1, total: run.questions.length }))}${q.source === 'capture' ? ` · ${escapeHtml(t('learn.quiz.fromCapture'))}` : ''}</p>
      <h3>${termHtml(pick(q.question))}</h3>
      <ul class="quiz-options">${q.options.map((o, i) => {
        const cls = !answered ? '' : i === q.answer ? 'right' : i === run.chosen ? 'wrong' : '';
        return `<li><button type="button" data-option="${i}" class="${cls}" ${answered ? 'disabled' : ''}>${escapeHtml(pick(o))}</button></li>`;
      }).join('')}</ul>
      ${answered ? `<div class="lesson-card"><p><b>${escapeHtml(run.chosen === q.answer ? t('learn.quiz.right') : t('learn.quiz.wrong'))}</b> ${termHtml(pick(q.explanation))}</p>
        ${q.kurose ? `<p class="muted">${escapeHtml(t('explain.kurose', { section: q.kurose }))}</p>` : ''}</div>
        <button type="button" class="primary" data-quiz-next>${escapeHtml(run.index + 1 >= run.questions.length ? t('learn.quiz.finish') : t('learn.quiz.next'))}</button>` : ''}`;
  }

  private glossaryHtml(): string {
    const q = this.search.trim().toLowerCase();
    const list = glossaryTerms().filter((g) => !q || [pick(g.term), pick(g.short), pick(g.long), ...(g.aliases ?? [])].some((x) => x.toLowerCase().includes(q)));
    if (list.length === 0) return `<p class="muted">${escapeHtml(t('learn.glossary.none'))}</p>`;
    return `<dl class="glossary-list">${list.map((g) => `<div class="glossary-entry" data-entry="${escapeHtml(g.id)}"><dt>${escapeHtml(pick(g.term))}</dt>
      <dd><b>${escapeHtml(pick(g.short))}</b> ${escapeHtml(pick(g.long))}${g.kurose ? ` <span class="muted">${escapeHtml(t('explain.kurose', { section: g.kurose }))}</span>` : ''}${this.jumpHtml(g.id)}</dd></div>`).join('')}</dl>`;
  }

  /** "Show packets with this" button for terms a packet can carry, with the number of matches in the open capture. */
  private jumpHtml(id: string): string {
    if (!this.capture || !filterForTerm(id)) return '';
    const rows = this.capture.rows();
    if (rows.length === 0) return `<div class="muted">${escapeHtml(t('learn.glossary.noCapture'))}</div>`;
    const n = countMatches(id, rows, this.capture.context);
    return n > 0
      ? `<div><button type="button" class="ghost" data-term-packets="${escapeHtml(id)}">${escapeHtml(t('learn.glossary.showPackets', { count: n }))}</button></div>`
      : `<div class="muted">${escapeHtml(t('learn.glossary.noMatch'))}</div>`;
  }

  // ----- behaviour -----

  private bind(): void {
    const q = <T extends HTMLElement>(sel: string) => this.host.querySelector<T>(sel);
    this.host.querySelectorAll<HTMLButtonElement>('[data-lesson]').forEach((b) => b.addEventListener('click', () => void this.openLesson(b.dataset.lesson!)));
    this.host.querySelectorAll<HTMLButtonElement>('[data-goto]').forEach((b) => b.addEventListener('click', () => void this.gotoStep(Number(b.dataset.goto))));
    q('[data-prev]')?.addEventListener('click', () => void this.gotoStep(this.step - 1));
    q('[data-next]')?.addEventListener('click', () => void this.gotoStep(this.step + 1));
    q('[data-go]')?.addEventListener('click', (e) => this.go((e.currentTarget as HTMLElement).dataset.go as 'lab' | 'tools'));
    q('[data-search-open]')?.addEventListener('click', () => void this.check(true));

    q<HTMLSelectElement>('[data-quiz-topic]')?.addEventListener('change', (e) => { this.quizTopic = (e.target as HTMLSelectElement).value; });
    q<HTMLInputElement>('[data-quiz-count]')?.addEventListener('change', (e) => { this.quizCount = Math.min(30, Math.max(3, Number((e.target as HTMLInputElement).value) || 10)); });
    q<HTMLInputElement>('[data-quiz-capture]')?.addEventListener('change', (e) => { this.quizCapture = (e.target as HTMLInputElement).checked; });
    this.host.querySelectorAll<HTMLButtonElement>('[data-quiz-start]').forEach((b) => b.addEventListener('click', () => void this.startQuiz()));
    this.host.querySelectorAll<HTMLButtonElement>('[data-option]').forEach((b) => b.addEventListener('click', () => {
      if (this.quiz && answerQuestion(this.quiz, Number(b.dataset.option)) !== null) this.render();
    }));
    q('[data-quiz-next]')?.addEventListener('click', () => { if (this.quiz) { this.quiz.index++; this.quiz.chosen = null; this.render(); } });

    this.bindJump();
    q<HTMLInputElement>('[data-search]')?.addEventListener('input', (e) => {
      this.search = (e.target as HTMLInputElement).value;
      const main = this.host.querySelector('.learn-main');
      if (main) { main.innerHTML = this.glossaryHtml(); this.bindJump(); }
    });
  }

  private bindJump(): void {
    this.host.querySelectorAll<HTMLButtonElement>('[data-term-packets]').forEach((b) => b.addEventListener('click', () => {
      const f = filterForTerm(b.dataset.termPackets!);
      if (f) this.capture?.show(f);
    }));
  }

  private async openLesson(id: string): Promise<void> {
    this.lesson = this.lessons.find((l) => l.id === id) ?? null;
    this.done = new Set();
    this.step = 0;
    await this.markStart();
    this.render();
    this.poll();
  }

  private async gotoStep(index: number): Promise<void> {
    if (!this.lesson || index < 0 || index >= this.lesson.steps.length) return;
    this.step = index;
    await this.markStart();
    this.render();
    this.poll();
  }

  /** Remembers where the capture is, so only traffic after this moment finishes the step. */
  private async markStart(): Promise<void> {
    try { this.start = await api.learnPosition(); } catch { this.start = { session: null, sequence: 0 }; }
  }

  private currentStep(): LessonStep | null { return this.lesson?.steps[this.step] ?? null; }

  private poll(): void {
    this.stopPolling();
    const s = this.currentStep();
    if (this.tab !== 'lessons' || !s?.watch?.length || this.done.has(this.step)) return;
    this.timer = window.setTimeout(() => void this.check(false), POLL_MS);
  }

  private stopPolling(): void { if (this.timer !== undefined) { window.clearTimeout(this.timer); this.timer = undefined; } }

  private async check(any: boolean): Promise<void> {
    const s = this.currentStep();
    if (!s?.watch?.length) return;
    const index = this.step;
    try {
      const r = await api.learnCheck(s.watch, this.start.sequence, this.start.session, any);
      if (r.done && index === this.step) { this.done.add(index); this.render(); return; }
    } catch { /* try again on the next poll */ }
    this.poll();
  }

  private async startQuiz(): Promise<void> {
    try { this.quiz = { questions: await api.learnQuiz(this.quizCount, this.quizTopic, this.quizCapture), index: 0, correct: 0, chosen: null }; }
    catch { this.quiz = { questions: [], index: 0, correct: 0, chosen: null }; }
    this.render();
  }
}
