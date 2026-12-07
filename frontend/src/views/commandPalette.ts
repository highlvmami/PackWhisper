// P14 — Ctrl+K command palette. Type to find any command ("kaydet", "tema", "sütun"),
// "#123" or ":123" to jump to a packet, or a host/app name to jump to a connection.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { icon } from '../icons';
import { commandLabel, rank, type Command } from '../commands';

export interface PaletteItem {
  kind: 'command' | 'packet' | 'connection';
  label: string;
  detail?: string;
  keys?: string;
  icon?: string;
  run: () => void;
}

export interface PaletteSource {
  commands: () => Command[];
  connections: () => { key: string; label: string; detail: string }[];
  goToPacket: (n: number) => boolean;
  selectConnection: (key: string) => void;
}

const MAX_ITEMS = 40;

/** Builds the result list for a query (pure, so it is unit tested). */
export function paletteItems(query: string, source: PaletteSource): PaletteItem[] {
  const q = query.trim();
  const jump = /^[#:]?\s*(\d+)$/.exec(q);
  const items: PaletteItem[] = [];
  if (jump) {
    const n = Number(jump[1]);
    items.push({ kind: 'packet', label: t('palette.goToPacket', { n }), icon: 'arrows', run: () => { source.goToPacket(n); } });
  }
  const commands = source.commands().filter((c) => !c.enabled || c.enabled());
  const ranked = rank(q, commands, (c) => `${commandLabel(c)} ${c.keywords ?? ''}`);
  for (const r of ranked) {
    items.push({ kind: 'command', label: commandLabel(r.item), keys: r.item.keys, icon: r.item.icon, run: r.item.run });
  }
  if (q.length >= 2 && !jump) {
    for (const r of rank(q, source.connections(), (c) => `${c.label} ${c.detail}`).slice(0, 15)) {
      items.push({ kind: 'connection', label: r.item.label, detail: r.item.detail, icon: 'link', run: () => source.selectConnection(r.item.key) });
    }
  }
  return items.slice(0, MAX_ITEMS);
}

export function openCommandPalette(dialog: HTMLDialogElement, source: PaletteSource, initial = ''): void {
  dialog.className = 'palette';
  dialog.innerHTML = `
    <div class="palette-box" role="combobox" aria-expanded="true" aria-haspopup="listbox">
      <div class="palette-input">${icon('search', 16)}<input type="text" spellcheck="false" autocomplete="off"
        aria-label="${escapeHtml(t('palette.title'))}" aria-controls="palette-list" placeholder="${escapeHtml(t('palette.placeholder'))}" /></div>
      <ul class="palette-list" id="palette-list" role="listbox"></ul>
      <div class="palette-hint muted">${escapeHtml(t('palette.hint'))}</div>
    </div>`;
  const input = dialog.querySelector('input')!;
  input.value = initial;
  const list = dialog.querySelector<HTMLUListElement>('.palette-list')!;
  let items: PaletteItem[] = [];
  let active = 0;

  const render = () => {
    items = paletteItems(input.value, source);
    active = Math.min(active, Math.max(0, items.length - 1));
    list.innerHTML = items.length === 0
      ? `<li class="palette-empty muted">${escapeHtml(t('palette.noResults'))}</li>`
      : items.map((item, i) => `<li role="option" id="pal-${i}" data-i="${i}" class="${i === active ? 'active' : ''}" aria-selected="${i === active}">
          <span class="menu-icon">${item.icon ? icon(item.icon, 14) : ''}</span>
          <span class="palette-label">${escapeHtml(item.label)}${item.detail ? ` <span class="muted">${escapeHtml(item.detail)}</span>` : ''}</span>
          <span class="palette-kind muted">${escapeHtml(item.keys ?? t(`palette.kind.${item.kind}`))}</span>
        </li>`).join('');
    input.setAttribute('aria-activedescendant', items.length ? `pal-${active}` : '');
    list.querySelector('.active')?.scrollIntoView({ block: 'nearest' });
  };
  const choose = (i: number) => {
    const item = items[i];
    if (!item) return;
    dialog.close();
    item.run();
  };

  input.addEventListener('input', () => { active = 0; render(); });
  input.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') active = (active + 1) % Math.max(1, items.length);
    else if (e.key === 'ArrowUp') active = (active - 1 + items.length) % Math.max(1, items.length);
    else if (e.key === 'Enter') { choose(active); e.preventDefault(); return; }
    else return;
    e.preventDefault();
    render();
  });
  list.addEventListener('click', (e) => {
    const li = (e.target as HTMLElement).closest<HTMLElement>('[data-i]');
    if (li) choose(Number(li.dataset.i));
  });
  dialog.addEventListener('click', (e) => { if (e.target === dialog) dialog.close(); });
  render();
  if (!dialog.open) dialog.showModal();
  input.focus();
}
