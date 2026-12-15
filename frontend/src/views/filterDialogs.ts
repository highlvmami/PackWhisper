// Item 20: the capture filter builder, "save this filter" and the list of saved filters.
import { buildBpf, type BpfParts } from '../bpfBuilder';
import { escapeHtml } from '../format';
import { t } from '../i18n';
import type { SavedFilter } from '../types';

const field = (name: string, label: string, extra = ''): string =>
  `<label>${escapeHtml(t(label))}<input type="text" name="${name}" autocomplete="off" spellcheck="false" ${extra}></label>`;

/** Opens the builder; resolves with the expression, or null when cancelled. */
export function openBpfBuilder(dialog: HTMLDialogElement): Promise<string | null> {
  return new Promise((resolve) => {
    dialog.innerHTML = `<form method="dialog" class="bpf-builder">
      <h2>${escapeHtml(t('bpfBuilder.title'))}</h2><p class="muted">${escapeHtml(t('bpfBuilder.help'))}</p>
      <label>${escapeHtml(t('bpfBuilder.protocol'))}<select name="protocol">${['', 'tcp', 'udp', 'icmp', 'icmp6', 'arp', 'ip', 'ip6'].map((v) => `<option value="${v}">${escapeHtml(v ? v.toUpperCase() : t('bpfBuilder.any'))}</option>`).join('')}</select></label>
      <label>${escapeHtml(t('bpfBuilder.direction'))}<select name="direction"><option value="">${escapeHtml(t('bpfBuilder.either'))}</option><option value="src">${escapeHtml(t('bpfBuilder.src'))}</option><option value="dst">${escapeHtml(t('bpfBuilder.dst'))}</option></select></label>
      ${field('host', 'bpfBuilder.host', 'placeholder="192.168.1.20"')}${field('net', 'bpfBuilder.net', 'placeholder="192.168.1.0/24"')}${field('port', 'bpfBuilder.port', 'placeholder="443 / 8000-8100"')}
      <label class="check"><input type="checkbox" name="not"> ${escapeHtml(t('bpfBuilder.not'))}</label>
      <p class="mono" data-bpf-out aria-live="polite"></p><p class="warn-note" data-bpf-err></p>
      <div class="dialog-actions"><button type="button" class="ghost" data-cancel>${escapeHtml(t('savedFilters.cancel'))}</button><button type="button" data-use disabled>${escapeHtml(t('bpfBuilder.use'))}</button></div>
    </form>`;
    const form = dialog.querySelector('form')!;
    const out = form.querySelector<HTMLElement>('[data-bpf-out]')!;
    const err = form.querySelector<HTMLElement>('[data-bpf-err]')!;
    const use = form.querySelector<HTMLButtonElement>('[data-use]')!;
    const read = (): BpfParts => {
      const v = (n: string): string => (form.elements.namedItem(n) as HTMLInputElement | HTMLSelectElement).value;
      return { protocol: v('protocol') as BpfParts['protocol'], direction: v('direction') as BpfParts['direction'], host: v('host'), net: v('net'), port: v('port'), not: (form.elements.namedItem('not') as HTMLInputElement).checked };
    };
    let value = '';
    const refresh = (): void => {
      const r = buildBpf(read());
      value = r.expression;
      out.textContent = r.expression;
      err.textContent = r.error ? t(`bpfBuilder.error.${r.error}`) : '';
      use.disabled = !r.expression;
    };
    let done = false;
    const finish = (v: string | null): void => { if (done) return; done = true; dialog.close(); resolve(v); };
    form.addEventListener('input', refresh);
    use.onclick = () => finish(value);
    form.querySelector<HTMLButtonElement>('[data-cancel]')!.onclick = () => finish(null);
    dialog.addEventListener('close', () => finish(null), { once: true });
    refresh();
    if (!dialog.open) dialog.showModal();
  });
}

/** Asks for a name; resolves with it, or null when cancelled. */
export function askFilterName(dialog: HTMLDialogElement, expression: string): Promise<string | null> {
  return new Promise((resolve) => {
    dialog.innerHTML = `<form method="dialog" class="save-filter"><h2>${escapeHtml(t('savedFilters.saveTitle'))}</h2>
      <p class="mono">${escapeHtml(expression)}</p>
      <label>${escapeHtml(t('savedFilters.name'))}<input type="text" name="name" maxlength="60" autocomplete="off"></label>
      <div class="dialog-actions"><button type="button" class="ghost" data-cancel>${escapeHtml(t('savedFilters.cancel'))}</button><button type="submit" value="ok">${escapeHtml(t('savedFilters.save'))}</button></div></form>`;
    const form = dialog.querySelector('form')!;
    let done = false;
    const finish = (v: string | null): void => { if (done) return; done = true; if (dialog.open) dialog.close(); resolve(v); };
    form.addEventListener('submit', (e) => { e.preventDefault(); const n = (form.elements.namedItem('name') as HTMLInputElement).value.trim(); finish(n || null); });
    form.querySelector<HTMLButtonElement>('[data-cancel]')!.onclick = () => finish(null);
    dialog.addEventListener('close', () => finish(null), { once: true });
    if (!dialog.open) dialog.showModal();
    form.querySelector<HTMLInputElement>('[name=name]')!.focus();
  });
}

/** Lists the saved filters of one kind with a delete button each; calls `onChange` with the full new list. */
export function openSavedFilters(dialog: HTMLDialogElement, all: SavedFilter[], kind: SavedFilter['kind'], onChange: (next: SavedFilter[]) => void, onPick: (expression: string) => void): void {
  let list = [...all];
  const render = (): void => {
    const mine = list.filter((f) => f.kind === kind);
    dialog.innerHTML = `<form method="dialog" class="saved-filters"><h2>${escapeHtml(t('savedFilters.title'))}</h2>
      ${mine.length === 0 ? `<p class="muted">${escapeHtml(t('savedFilters.none'))}</p>` : `<ul>${mine.map((f) => `<li><button type="button" class="link" data-use="${escapeHtml(f.name)}">${escapeHtml(f.name)}</button>
        <span class="mono small muted">${escapeHtml(f.expression)}</span> <button type="button" class="ghost" data-del="${escapeHtml(f.name)}">${escapeHtml(t('savedFilters.delete'))}</button></li>`).join('')}</ul>`}
      <div class="dialog-actions"><button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button></div></form>`;
  };
  dialog.onclick = (e) => {
    const b = (e.target as HTMLElement).closest<HTMLElement>('button');
    if (!b) return;
    if (b.dataset.del) { list = list.filter((f) => !(f.kind === kind && f.name === b.dataset.del)); onChange(list); render(); }
    else if (b.dataset.use) { const f = list.find((x) => x.kind === kind && x.name === b.dataset.use); if (f) { dialog.close(); onPick(f.expression); } }
  };
  render();
  if (!dialog.open) dialog.showModal();
}

/** Adds or replaces a saved filter. */
export function withSavedFilter(list: readonly SavedFilter[], next: SavedFilter): SavedFilter[] {
  return [...list.filter((f) => !(f.kind === next.kind && f.name === next.name)), next];
}
