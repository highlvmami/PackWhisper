// Folder of captures: type or paste a folder path, get one summary table (one row per file) and export it as CSV.
import { t } from '../i18n';
import { escapeHtml, formatBytes, formatDuration, formatNumber } from '../format';
import { saveBlob } from '../exportImage';
import { sortRows, toCsv, type Row } from '../tableExport';
import { folderRows, folderTotals, type FolderResult } from '../folderSummary';

const KEY = 'pw.folder';
const COLUMNS = ['file', 'sizeBytes', 'durationSeconds', 'packets', 'connections', 'bytes', 'avgRttMs', 'retransmissionPercent', 'quality', 'topApp', 'topProtocol'] as const;

export function openFolderDialog(
  dialog: HTMLDialogElement,
  run: (path: string, recursive: boolean) => Promise<FolderResult>,
): void {
  let rows: Row[] = [];
  let sortKey = 'file';
  let desc = false;
  const saved = localStorage.getItem(KEY) ?? '';
  dialog.innerHTML = `
    <form method="dialog" class="coloring-dialog folder-dialog">
      <h2>${escapeHtml(t('folder.title'))}</h2>
      <p class="muted">${escapeHtml(t('folder.help'))}</p>
      <div class="row">
        <input type="text" data-path value="${escapeHtml(saved)}" placeholder="${escapeHtml(t('folder.placeholder'))}" aria-label="${escapeHtml(t('folder.path'))}" />
        <label class="muted"><input type="checkbox" data-recursive /> ${escapeHtml(t('folder.recursive'))}</label>
        <button type="button" data-run>${escapeHtml(t('folder.run'))}</button>
      </div>
      <div data-out class="muted"></div>
      <div class="dialog-actions">
        <button type="button" class="ghost" data-csv disabled>${escapeHtml(t('folder.csv'))}</button>
        <span class="spacer"></span>
        <button value="close" class="ghost">${escapeHtml(t('detail.close'))}</button>
      </div>
    </form>`;
  const out = dialog.querySelector<HTMLElement>('[data-out]')!;
  const path = dialog.querySelector<HTMLInputElement>('[data-path]')!;
  const csv = dialog.querySelector<HTMLButtonElement>('[data-csv]')!;
  let result: FolderResult | null = null;

  const cell = (key: string, v: Row[string]): string => {
    if (v === null || v === undefined || v === '') return '<span class="muted">-</span>';
    switch (key) {
      case 'sizeBytes': case 'bytes': return formatBytes(Number(v));
      case 'durationSeconds': return formatDuration(Number(v));
      case 'packets': case 'connections': return formatNumber(Number(v));
      case 'avgRttMs': return `${formatNumber(Number(v), 1)} ms`;
      case 'retransmissionPercent': return `${formatNumber(Number(v), 2)} %`;
      case 'quality': return `${v}/100`;
      default: return escapeHtml(String(v));
    }
  };

  const draw = (): void => {
    if (!result) return;
    const totals = folderTotals(result);
    const sorted = sortRows(rows, sortKey, desc);
    out.innerHTML = `
      <p>${escapeHtml(t('folder.totals', { files: totals.files, packets: formatNumber(totals.packets), bytes: formatBytes(totals.bytes) }))}
        ${totals.failed ? `<span class="warn">${escapeHtml(t('folder.failed', { count: totals.failed }))}</span>` : ''}
        ${result.truncated ? `<span class="warn">${escapeHtml(t('folder.truncated'))}</span>` : ''}</p>
      <div class="table-scroll"><table class="analysis-table">
        <thead><tr>${COLUMNS.map((c) => `<th><button type="button" class="ghost" data-sort="${c}">${escapeHtml(t(`folder.col.${c}`))}${c === sortKey ? (desc ? ' ▼' : ' ▲') : ''}</button></th>`).join('')}</tr></thead>
        <tbody>${sorted.map((r) => `<tr${r.error ? ` title="${escapeHtml(String(r.error))}" class="warn"` : ''}>${COLUMNS.map((c) => `<td>${c === 'file' && r.error ? `${escapeHtml(String(r.file))} (${escapeHtml(t('folder.unreadable'))})` : cell(c, r[c])}</td>`).join('')}</tr>`).join('')}</tbody>
      </table></div>`;
    out.querySelectorAll<HTMLButtonElement>('[data-sort]').forEach((b) => b.addEventListener('click', () => {
      desc = sortKey === b.dataset.sort ? !desc : false;
      sortKey = b.dataset.sort!;
      draw();
    }));
  };

  dialog.querySelector<HTMLButtonElement>('[data-run]')!.addEventListener('click', async () => {
    const p = path.value.trim();
    if (!p) return;
    localStorage.setItem(KEY, p);
    out.textContent = t('folder.working');
    csv.disabled = true;
    try {
      result = await run(p, dialog.querySelector<HTMLInputElement>('[data-recursive]')!.checked);
      rows = folderRows(result);
      csv.disabled = rows.length === 0;
      if (rows.length === 0) out.textContent = t('folder.none');
      else draw();
    } catch (e) {
      out.textContent = e instanceof Error ? e.message : String(e);
    }
  });
  csv.addEventListener('click', () => saveBlob(new Blob([toCsv(sortRows(rows, sortKey, desc), [...COLUMNS, 'error'])], { type: 'text/csv;charset=utf-8' }), 'folder-summary.csv'));
  if (!dialog.open) dialog.showModal();
}
