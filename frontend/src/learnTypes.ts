// Shapes of the /api/learn answers (Stage 12, E2-E4). Texts carry both languages; the UI picks the current one.
export interface LocalText { tr: string; en: string }
export interface LessonStep { id: string; text: LocalText; hint?: LocalText; watch?: string[]; go?: 'lab' | 'tools' }
export interface Lesson { id: string; order: number; title: LocalText; summary: LocalText; kurose?: string; steps: LessonStep[] }
export interface QuizQuestion {
  id: string; topic: string; question: LocalText; options: LocalText[]; answer: number; explanation: LocalText; source?: string; kurose?: string;
}
export interface GlossaryTerm { id: string; term: LocalText; short: LocalText; long: LocalText; kurose?: string; aliases?: string[] }
export interface Position { session: string | null; sequence: number }
export interface StepCheck { done: boolean; sequence: number | null; packet: number | null; kind: string | null }
