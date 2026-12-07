// G4 — "Yer işaretleri" panel under the explanation: every bookmarked packet/connection with
// its note. Click to jump, edit the note in place, remove with ×.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import type { BookmarkSet } from '../bookmarks';
import type { Bookmark } from '../types';

export interface BookmarkPanelActions {
  jump: (b: Bookmark) => void;
  save: (b: Bookmark, note: string) => void;
  remove: (b: Bookmark) => void;
  toggleCurrent: () => void;
  label: (b: Bookmark) => string;
  canBookmark: () => boolean;
}

export class BookmarkPanel {
  private editing: string | null = null;

  constructor(private readonly host: HTMLElement, private readonly set: BookmarkSet, private readonly actions: BookmarkPanelActions) {
    host.classList.add('bookmark-panel');
    set.onChange(() => this.render());
    host.addEventListener('click', (e) => {
      const el = e.target as HTMLElement;
      if (el.closest('[data-add]')) { actions.toggleCurrent(); return; }
      const item = el.closest<HTMLElement>('[data-id]');
      const b = item ? this.find(item.dataset.id!) : undefined;
      if (!b) return;
      if (el.closest('[data-remove]')) actions.remove(b);
      else if (el.closest('[data-edit]')) { this.editing = b.id; this.render(); this.focusEditor(); }
      else if (!el.closest('textarea, [data-note-save], [data-note-cancel]')) actions.jump(b);
      if (el.closest('[data-note-save]')) {
        actions.save(b, item!.querySelector('textarea')!.value);
        this.editing = null;
      }
      if (el.closest('[data-note-cancel]')) { this.editing = null; this.render(); }
    });
    host.addEventListener('keydown', (e) => {
      const area = e.target as HTMLElement;
      if (!(area instanceof HTMLTextAreaElement)) return;
      if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) area.closest('[data-id]')?.querySelector<HTMLButtonElement>('[data-note-save]')?.click();
      if (e.key === 'Escape') { e.stopPropagation(); this.editing = null; this.render(); }
    });
    this.render();
  }

  /** Opens the note editor for a bookmark (right after creating it with B). */
  edit(id: string): void {
    this.editing = id;
    this.render();
    this.focusEditor();
  }

  render(): void {
    const items = this.set.list();
    this.host.innerHTML = `
      <div class="bp-head">
        <h2>${escapeHtml(t('bookmarks.title'))}</h2>
        <button type="button" class="ghost small" data-add ${this.actions.canBookmark() ? '' : 'disabled'} title="B">${escapeHtml(t('bookmarks.add'))}</button>
      </div>
      ${items.length === 0 ? `<p class="muted">${escapeHtml(t('bookmarks.empty'))}</p>` : `<ul>${items.map((b) => this.item(b)).join('')}</ul>`}`;
  }

  private item(b: Bookmark): string {
    const label = this.actions.label(b);
    const editing = this.editing === b.id;
    return `<li class="bp-item" data-id="${escapeHtml(b.id)}">
      <div class="bp-row">
        <span class="bp-star">★</span>
        <span class="bp-label" title="${escapeHtml(t('bookmarks.jump'))}">${escapeHtml(label)}</span>
        <button type="button" class="ghost icon small" data-edit title="${escapeHtml(t('bookmarks.editNote'))}">✎</button>
        <button type="button" class="ghost icon small" data-remove title="${escapeHtml(t('bookmarks.remove'))}">×</button>
      </div>
      ${editing
        ? `<textarea rows="3" maxlength="4000" placeholder="${escapeHtml(t('bookmarks.notePlaceholder'))}">${escapeHtml(b.note)}</textarea>
           <div class="bp-actions"><button type="button" class="small" data-note-save>${escapeHtml(t('bookmarks.save'))}</button>
           <button type="button" class="ghost small" data-note-cancel>${escapeHtml(t('bookmarks.cancel'))}</button></div>`
        : b.note ? `<p class="bp-note">${escapeHtml(b.note)}</p>` : ''}
    </li>`;
  }

  private find(id: string): Bookmark | undefined {
    return this.set.list().find((b) => b.id === id);
  }

  private focusEditor(): void {
    this.host.querySelector<HTMLTextAreaElement>('textarea')?.focus();
  }
}
