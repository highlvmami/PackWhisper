// P12/P13 — the popup menu used by both the menu bar and the right-click menus.
// Follows the WAI-ARIA menu pattern: ↑/↓ move, Enter/Space run, Esc closes, typing a
// letter jumps to the next item starting with it.
import { escapeHtml } from '../format';
import { icon } from '../icons';
import { commandLabel, isSeparator, type MenuEntry } from '../commands';

export interface OpenMenu {
  close(): void;
  readonly element: HTMLElement;
}

let current: OpenMenu | null = null;

export function closeMenus(): void {
  current?.close();
}

export interface MenuOptions {
  /** Called after the menu closed (by a choice, Esc, a click outside or another menu). */
  onClose?: () => void;
  /** ←/→ inside a menu-bar menu move to the neighbouring menu. */
  onSide?: (direction: -1 | 1) => void;
  /** Return focus here on Esc. */
  returnFocus?: HTMLElement | null;
  label?: string;
}

/** Opens a menu at (x, y) in viewport pixels; keeps it inside the window. */
export function showMenu(entries: readonly MenuEntry[], x: number, y: number, options: MenuOptions = {}): OpenMenu {
  closeMenus();
  const menu = document.createElement('div');
  menu.className = 'popup-menu';
  menu.setAttribute('role', 'menu');
  if (options.label) menu.setAttribute('aria-label', options.label);

  const items: { el: HTMLElement; run: () => void }[] = [];
  let html = '';
  entries.forEach((entry, i) => {
    if (isSeparator(entry)) {
      html += '<div class="menu-sep" role="separator"></div>';
      return;
    }
    const enabled = entry.enabled ? entry.enabled() : true;
    const checked = entry.checked?.();
    const role = checked === undefined ? 'menuitem' : 'menuitemcheckbox';
    html += `<div class="menu-item" role="${role}" tabindex="-1" data-i="${i}" ${enabled ? '' : 'aria-disabled="true"'} ${checked === undefined ? '' : `aria-checked="${checked}"`}>
      <span class="menu-icon">${checked ? icon('check', 14) : entry.icon ? icon(entry.icon, 14) : ''}</span>
      <span class="menu-label">${escapeHtml(commandLabel(entry))}</span>
      <span class="menu-keys">${escapeHtml(entry.keys ?? '')}</span>
    </div>`;
  });
  menu.innerHTML = html;
  document.body.appendChild(menu);
  menu.querySelectorAll<HTMLElement>('.menu-item').forEach((el) => {
    const entry = entries[Number(el.dataset.i)];
    if (isSeparator(entry)) return;
    items.push({ el, run: () => entry.run() });
  });

  // Keep inside the viewport.
  const rect = menu.getBoundingClientRect();
  const left = Math.max(4, Math.min(x, window.innerWidth - rect.width - 4));
  const top = y + rect.height > window.innerHeight - 4 ? Math.max(4, y - rect.height) : y;
  menu.style.left = `${left}px`;
  menu.style.top = `${top}px`;

  const enabledItems = () => items.filter((i) => i.el.getAttribute('aria-disabled') !== 'true');
  const focusAt = (index: number) => {
    const list = enabledItems();
    if (list.length === 0) return;
    list[(index + list.length) % list.length].el.focus();
  };
  const focusedIndex = () => enabledItems().findIndex((i) => i.el === document.activeElement);

  let closed = false;
  const close = () => {
    if (closed) return;
    closed = true;
    menu.remove();
    document.removeEventListener('pointerdown', outside, true);
    window.removeEventListener('blur', close);
    window.removeEventListener('resize', close);
    if (current === handle) current = null;
    options.onClose?.();
  };
  const choose = (el: HTMLElement) => {
    if (el.getAttribute('aria-disabled') === 'true') return;
    const item = items.find((i) => i.el === el);
    close();
    options.returnFocus?.focus();
    item?.run();
  };
  const outside = (e: Event) => {
    if (!menu.contains(e.target as Node)) close();
  };

  menu.addEventListener('click', (e) => {
    const el = (e.target as HTMLElement).closest<HTMLElement>('.menu-item');
    if (el) choose(el);
  });
  menu.addEventListener('pointermove', (e) => {
    const el = (e.target as HTMLElement).closest<HTMLElement>('.menu-item');
    if (el && el.getAttribute('aria-disabled') !== 'true') el.focus();
  });
  menu.addEventListener('keydown', (e) => {
    switch (e.key) {
      case 'ArrowDown': focusAt(focusedIndex() + 1); break;
      case 'ArrowUp': focusAt(focusedIndex() - 1); break;
      case 'Home': focusAt(0); break;
      case 'End': focusAt(-1); break;
      case 'Enter': case ' ':
        if (document.activeElement instanceof HTMLElement && menu.contains(document.activeElement)) choose(document.activeElement);
        break;
      case 'Escape': close(); options.returnFocus?.focus(); break;
      case 'Tab': close(); return;
      case 'ArrowLeft': case 'ArrowRight':
        if (!options.onSide) return;
        options.onSide(e.key === 'ArrowLeft' ? -1 : 1);
        break;
      default: {
        if (e.key.length !== 1) return;
        const letter = e.key.toLocaleLowerCase('tr');
        const list = enabledItems();
        const start = focusedIndex();
        for (let k = 1; k <= list.length; k++) {
          const item = list[(start + k) % list.length];
          if (item.el.querySelector('.menu-label')!.textContent!.toLocaleLowerCase('tr').startsWith(letter)) { item.el.focus(); break; }
        }
      }
    }
    e.preventDefault();
    e.stopPropagation();
  });
  // Deferred so the click that opened the menu doesn't close it.
  setTimeout(() => document.addEventListener('pointerdown', outside, true));
  window.addEventListener('blur', close);
  window.addEventListener('resize', close);

  const handle: OpenMenu = { close, element: menu };
  current = handle;
  focusAt(0);
  return handle;
}
