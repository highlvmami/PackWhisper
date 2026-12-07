// P12 — classic desktop menu bar (Dosya, Düzen, Görünüm, Yakala, Analiz, İstatistikler,
// Yardım). Every entry is a command from the registry, so menus, shortcuts and the Ctrl+K
// palette always agree. Alt or F10 focuses the bar; ←/→ move between menus.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import type { MenuEntry } from '../commands';
import { closeMenus, showMenu } from './menu';

export interface MenuDefinition {
  id: string;
  /** i18n key */
  label: string;
  entries: () => MenuEntry[];
}

export class MenuBar {
  private open: number | null = null;

  constructor(private readonly host: HTMLElement, private readonly menus: readonly MenuDefinition[]) {
    host.classList.add('menubar');
    host.setAttribute('role', 'menubar');
    host.addEventListener('click', (e) => {
      const button = (e.target as HTMLElement).closest<HTMLElement>('[data-menu]');
      if (!button) return;
      const index = Number(button.dataset.menu);
      if (this.open === index) closeMenus();
      else this.openMenu(index);
    });
    // Hovering another title while a menu is open switches to it, as in Windows apps.
    host.addEventListener('pointerover', (e) => {
      const button = (e.target as HTMLElement).closest<HTMLElement>('[data-menu]');
      if (button && this.open !== null && Number(button.dataset.menu) !== this.open) this.openMenu(Number(button.dataset.menu));
    });
    host.addEventListener('keydown', (e) => {
      const buttons = this.buttons();
      const index = buttons.indexOf(document.activeElement as HTMLElement);
      if (index < 0) return;
      if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
        buttons[(index + (e.key === 'ArrowRight' ? 1 : -1) + buttons.length) % buttons.length].focus();
      } else if (e.key === 'ArrowDown' || e.key === 'Enter' || e.key === ' ') {
        this.openMenu(index);
      } else if (e.key === 'Escape') {
        (document.activeElement as HTMLElement).blur();
      } else return;
      e.preventDefault();
    });
    this.render();
  }

  render(): void {
    this.host.innerHTML = this.menus
      .map((m, i) => `<button type="button" class="menubar-item" role="menuitem" aria-haspopup="menu" aria-expanded="${this.open === i}" tabindex="${i === 0 ? 0 : -1}" data-menu="${i}">${escapeHtml(t(m.label))}</button>`)
      .join('');
  }

  /** Alt / F10: focus the first menu title (keyboard users, P17). */
  focus(): void {
    this.buttons()[0]?.focus();
  }

  private buttons(): HTMLElement[] {
    return [...this.host.querySelectorAll<HTMLElement>('[data-menu]')];
  }

  private openMenu(index: number): void {
    const button = this.buttons()[index];
    if (!button) return;
    const rect = button.getBoundingClientRect();
    this.open = index;
    this.buttons().forEach((b, i) => b.setAttribute('aria-expanded', String(i === index)));
    button.classList.add('open');
    showMenu(this.menus[index].entries(), rect.left, rect.bottom + 2, {
      label: t(this.menus[index].label),
      returnFocus: button,
      onSide: (d) => this.openMenu((index + d + this.menus.length) % this.menus.length),
      onClose: () => {
        button.classList.remove('open');
        button.setAttribute('aria-expanded', 'false');
        if (this.open === index) this.open = null;
      },
    });
  }
}
