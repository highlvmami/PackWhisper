// PackWhisper web UI. Stage 1: interface picker, live capture, file open, packet list.
// Stage 4: window layout (connections | tabbed views | "Bu ne demek?"), arrow diagram (C1),
// packet onion + hex (C2, C9), display filter (G1), timeline (G2), theme (G3), shortcuts (G6).
// Stage 5: capture filter (A4), applications (A5), ring buffer status (A6), export (A3),
// bookmarks, notes and session files (G4).
import './styles/app.css';
import { api, ApiError, download, uploadCaptureFile } from './api';
import { BookmarkSet, toRanges } from './bookmarks';
import { BookmarkPanel } from './views/bookmarkPanel';
import { CaptureFilterBox } from './views/captureFilter';
import { openSaveDialog, type ExportScope } from './views/saveDialog';
import { connectLive } from './live';
import { onLanguageChange, setLanguage, t } from './i18n';
import { escapeHtml, formatBytes, formatNumber } from './format';
import { PacketList } from './views/packetList';
import { ConnectionList, displayName } from './views/connectionList';
import { ArrowDiagram } from './views/arrowDiagram';
import { OnionView } from './views/onionView';
import { renderExplainPanel, type ExplainSubject } from './views/explainPanel';
import { Timeline } from './views/timeline';
import { openShortcutsDialog } from './views/shortcutsDialog';
import { SessionStore } from './store';
import { Playback } from './playback';
import { connectionTarget, parseFilter, PRESET_FILTERS, rowTarget, type FilterTarget } from './filter';
import { matchShortcut } from './shortcuts';
import { renderNpcapBanner } from './views/npcapBanner';
import { openSettingsDialog } from './views/settingsDialog';
import { renderUpdateDialog } from './views/updateDialog';
import type { AppInfo, AppSettings, Bookmark, CaptureInterface, NpcapStatus, PacketDetail, PacketRow, SessionStatus, UpdateStatus } from './types';

interface State {
  app: AppInfo | null;
  settings: AppSettings | null;
  npcap: NpcapStatus | null;
  interfaces: CaptureInterface[];
  activity: Map<string, boolean>;
  lastBytes: Map<string, number>;
  selectedInterface: string | null;
  session: SessionStatus | null;
  sessionId: string | null;
  connected: boolean;
  upload: { name: string; abort: () => void; fraction: number } | null;
  update: UpdateStatus | null;
  message: { text: string; kind: 'info' | 'error' } | null;
  tab: Tab;
  selectedConnection: string | null;
  selectedPacket: number | null;
  packet: PacketDetail | null;
  filterText: string;
  filter: ((t: FilterTarget) => boolean) | null;
  explain: ExplainSubject | null;
}

const TABS = ['packets', 'arrows', 'onion', 'charts', 'map', 'graph', 'analyses'] as const;
type Tab = (typeof TABS)[number];
/** Tabs whose content arrives in later stages (C3–C8 in stage 7, F/N in stage 8). */
const LATER: Partial<Record<Tab, string>> = { charts: '7', map: '7', graph: '7', analyses: '8' };

const state: State = {
  app: null,
  settings: null,
  npcap: null,
  interfaces: [],
  activity: new Map(),
  lastBytes: new Map(),
  selectedInterface: null,
  session: null,
  sessionId: null,
  connected: false,
  upload: null,
  update: null,
  message: null,
  tab: 'packets',
  selectedConnection: null,
  selectedPacket: null,
  packet: null,
  filterText: '',
  filter: null,
  explain: null,
};

const MODES = ['live', 'file', 'lab', 'tools', 'learn', 'demo'] as const;

document.querySelector<HTMLDivElement>('#app')!.innerHTML = `
  <header class="topbar">
    <div class="brand"><img alt="" src="/branding/logo.svg" width="28" height="28" /><span data-app-name>PackWhisper</span></div>
    <nav class="modes" data-modes></nav>
    <div class="capture-controls">
      <select data-interface aria-label="interface"></select>
      <button type="button" class="ghost icon" data-refresh>⟳</button>
      <div data-capture-filter></div>
      <button type="button" data-start></button>
      <button type="button" data-pause class="ghost"></button>
      <button type="button" data-stop class="ghost"></button>
      <span class="divider"></span>
      <button type="button" data-open class="ghost"></button>
      <button type="button" data-save class="ghost"></button>
      <input type="file" data-file accept=".pcap,.pcapng,.cap,.pwsession" hidden />
    </div>
    <div class="filter-box">
      <input class="filter" data-filter spellcheck="false" autocomplete="off" />
      <select class="filter-presets" data-presets></select>
    </div>
    <button type="button" class="ghost icon" data-theme-toggle><svg width="14" height="14" viewBox="0 0 16 16" aria-hidden="true"><circle cx="8" cy="8" r="6.5" fill="none" stroke="currentColor" stroke-width="1.5"/><path d="M8 1.5a6.5 6.5 0 0 1 0 13z" fill="currentColor"/></svg></button>
    <button type="button" class="ghost icon" data-help>?</button>
    <button type="button" class="ghost icon" data-settings aria-label="settings">⚙</button>
  </header>
  <section class="banner" data-npcap hidden></section>
  <div class="message" data-message hidden></div>
  <main class="workspace">
    <aside class="left-panel" data-connections></aside>
    <section class="center">
      <nav class="tabs" data-tabs role="tablist"></nav>
      <div class="tab-pages">
        <section class="tab-page list-host" data-page="packets" data-list></section>
        <section class="tab-page" data-page="arrows" data-arrows hidden></section>
        <section class="tab-page" data-page="onion" data-onion hidden></section>
        <section class="tab-page later" data-page="charts" hidden></section>
        <section class="tab-page later" data-page="map" hidden></section>
        <section class="tab-page later" data-page="graph" hidden></section>
        <section class="tab-page later" data-page="analyses" hidden></section>
      </div>
    </section>
    <aside class="right-panel"><div data-explain></div><div data-bookmarks></div></aside>
  </main>
  <section class="timeline-host" data-timeline></section>
  <div class="drop-overlay" data-drop hidden></div>
  <div class="upload" data-upload hidden></div>
  <footer class="statusbar" data-status></footer>
  <dialog data-dialog></dialog>
  <dialog data-help-dialog></dialog>
  <dialog data-update-dialog class="update-dialog"></dialog>
  <dialog data-save-dialog></dialog>
  <dialog data-small-dialog></dialog>`;

const $ = <T extends HTMLElement>(selector: string) => document.querySelector<T>(selector)!;
const ui = {
  appName: $('[data-app-name]'),
  modes: $('[data-modes]'),
  iface: $<HTMLSelectElement>('[data-interface]'),
  refresh: $<HTMLButtonElement>('[data-refresh]'),
  start: $<HTMLButtonElement>('[data-start]'),
  pause: $<HTMLButtonElement>('[data-pause]'),
  stop: $<HTMLButtonElement>('[data-stop]'),
  open: $<HTMLButtonElement>('[data-open]'),
  save: $<HTMLButtonElement>('[data-save]'),
  saveDialog: $<HTMLDialogElement>('[data-save-dialog]'),
  smallDialog: $<HTMLDialogElement>('[data-small-dialog]'),
  file: $<HTMLInputElement>('[data-file]'),
  filter: $<HTMLInputElement>('[data-filter]'),
  presets: $<HTMLSelectElement>('[data-presets]'),
  themeToggle: $<HTMLButtonElement>('[data-theme-toggle]'),
  help: $<HTMLButtonElement>('[data-help]'),
  settings: $<HTMLButtonElement>('[data-settings]'),
  npcap: $('[data-npcap]'),
  message: $('[data-message]'),
  tabs: $('[data-tabs]'),
  explain: $('[data-explain]'),
  drop: $('[data-drop]'),
  upload: $('[data-upload]'),
  status: $('[data-status]'),
  dialog: $<HTMLDialogElement>('[data-dialog]'),
  helpDialog: $<HTMLDialogElement>('[data-help-dialog]'),
  updateDialog: $<HTMLDialogElement>('[data-update-dialog]'),
};

const store = new SessionStore();
const playback = new Playback();
const list = new PacketList($('[data-list]'), 5000, (n) => void selectPacket(n, 'list'));
const connections = new ConnectionList($('[data-connections]'), (key) => void selectConnection(key));
const arrows = new ArrowDiagram($('[data-arrows]'), {
  onSelect: (arrow) => {
    setExplain({ kind: 'arrow', arrow });
    void selectPacket(arrow.packet, 'arrows');
  },
});
const onion = new OnionView($('[data-onion]'), {
  onField: (ref, layer) => setExplain({ kind: 'field', field: ref.field, layer }),
  onLayer: (layer) => setExplain({ kind: 'layer', layer }),
});
const timeline = new Timeline($('[data-timeline]'), playback, () =>
  state.selectedConnection && state.tab === 'arrows' ? arrows.times() : store.packetTimes);
timeline.setTimes(() => store.packetTimes);
const bookmarks = new BookmarkSet();
const captureFilter = new CaptureFilterBox($('[data-capture-filter]'), ui.smallDialog, (text) => showMessage(text, 'error'));
const bookmarkPanel = new BookmarkPanel($('[data-bookmarks]'), bookmarks, {
  jump: (b) => {
    if (b.kind === 'packet') { showTab('packets'); void selectPacket(Number(b.target), 'timeline'); }
    else void selectConnection(b.target);
  },
  save: (b, note) => void saveBookmark(b.kind, b.target, note),
  remove: (b) => void removeBookmark(b),
  toggleCurrent: () => void toggleBookmark(),
  label: bookmarkLabel,
  canBookmark: () => state.selectedPacket !== null || state.selectedConnection !== null,
});
bookmarks.onChange(() => {
  list.setMarked(bookmarks.packetNumbers());
  connections.setMarked(bookmarks.connectionKeys());
  if (state.filterText) applyFilter(state.filterText);
  renderStatus();
});

// ---------- rendering ----------

function renderStatic(): void {
  ui.modes.innerHTML = MODES.map((m) => {
    const enabled = m === 'live' || m === 'file';
    return `<button type="button" class="mode ${m === 'live' ? 'active' : ''}" ${enabled ? '' : 'disabled'}
      title="${escapeHtml(enabled ? t(`modes.${m}`) : t('modes.comingSoon'))}">${escapeHtml(t(`modes.${m}`))}</button>`;
  }).join('');
  ui.open.textContent = t('file.open');
  ui.save.textContent = t('capture.save');
  ui.save.title = 'Ctrl+S';
  captureFilter.retranslate();
  bookmarkPanel.render();
  ui.refresh.title = t('capture.refresh');
  ui.filter.placeholder = t('filter.placeholder');
  ui.filter.title = t('filter.help');
  ui.presets.innerHTML = `<option value="">${escapeHtml(t('filter.presets.title'))}</option>` + PRESET_FILTERS.map(
    (p) => `<option value="${escapeHtml(p.filter)}">${escapeHtml(t(`filter.presets.${p.id}`))} — ${escapeHtml(p.filter)}</option>`,
  ).join('');
  ui.themeToggle.title = t('theme.toggle');
  ui.help.title = t('shortcuts.title');
  renderTabs();
  for (const [tab, stage] of Object.entries(LATER)) {
    $(`[data-page="${tab}"]`).innerHTML = `<div class="empty">${escapeHtml(t('tabs.later', { stage: stage! }))}</div>`;
  }
  connections.retranslate();
  arrows.retranslate();
  onion.retranslate();
  timeline.retranslate();
  renderExplainPanel(ui.explain, state.explain);
  ui.drop.textContent = t('file.drop');
  renderInterfaces();
  renderControls();
  renderStatus();
  renderNpcapBanner(ui.npcap, state.npcap, state.app?.isDesktop ?? false);
  renderMessage();
  renderUpload();
  list.retranslate();
}

function renderInterfaces(): void {
  if (!state.npcap?.canCapture) {
    ui.iface.innerHTML = `<option>${escapeHtml(t('status.npcapMissing'))}</option>`;
    ui.iface.disabled = true;
    return;
  }
  if (state.interfaces.length === 0) {
    ui.iface.innerHTML = `<option>${escapeHtml(t('capture.noInterfaces'))}</option>`;
    ui.iface.disabled = true;
    return;
  }
  ui.iface.disabled = false;
  ui.iface.innerHTML = state.interfaces
    .map((i) => {
      const dot = state.activity.get(i.id) ? '●' : '○';
      const address = i.addresses.find((a) => !a.includes(':')) ?? i.addresses[0] ?? t('capture.noAddress');
      const label = `${dot} ${i.friendlyName} — ${address} · ${t(`kinds.${i.kind}`)}${i.isDefault ? ` (${t('capture.default')})` : ''}`;
      return `<option value="${escapeHtml(i.id)}" title="${escapeHtml(i.description)}">${escapeHtml(label)}</option>`;
    })
    .join('');
  if (state.selectedInterface) ui.iface.value = state.selectedInterface;
  ui.iface.title = t('capture.promiscuousNote');
}

function renderControls(): void {
  const s = state.session?.state ?? 'idle';
  const live = state.session?.sourceKind === 'live';
  const running = s === 'running' || s === 'paused';
  ui.start.textContent = t('capture.start');
  ui.pause.textContent = s === 'paused' ? t('capture.resume') : t('capture.pause');
  ui.stop.textContent = t('capture.stop');
  ui.start.disabled = !state.npcap?.canCapture || state.interfaces.length === 0 || (running && live) || state.upload !== null;
  ui.pause.disabled = !running;
  ui.stop.disabled = !running;
  ui.open.disabled = state.upload !== null;
  ui.save.disabled = state.upload !== null || (state.session?.packets ?? 0) === 0;
  captureFilter.setLocked(running && live);
}

function renderStatus(): void {
  const s = state.session;
  const stateName = s?.state ?? 'idle';
  const parts = [
    `<span class="state state-${stateName}">${escapeHtml(t(`status.state.${stateName}`))}${s?.sourceName ? ` · ${escapeHtml(s.sourceName)}` : ''}</span>`,
    `<span>${escapeHtml(t('status.packets', { count: formatNumber(s?.packets ?? 0) }))} (${formatBytes(s?.bytes ?? 0)})</span>`,
    `<span>${escapeHtml(t('status.rate', { rate: formatNumber(s?.packetsPerSecond ?? 0) }))}</span>`,
    `<span>${escapeHtml(t('status.tracking', { connections: formatNumber(s?.connections ?? 0), events: formatNumber(s?.events ?? 0) }))}</span>`,
    `<span>${escapeHtml(t('status.memory', { mb: formatNumber((s?.managedMemoryBytes ?? 0) / 1048576) }))}</span>`,
  ];
  if (s?.bufferLimitBytes) {
    parts.push(`<span title="${escapeHtml(t('status.bufferHelp'))}">${escapeHtml(t('status.buffer', {
      used: formatNumber(Math.round((s.bufferBytes ?? 0) / 1048576)), limit: formatNumber(Math.round(s.bufferLimitBytes / 1048576)),
    }))}</span>`);
  }
  if (s?.evicted) parts.push(`<span class="warn" title="${escapeHtml(t('status.bufferHelp'))}">${escapeHtml(t('status.evicted', { count: formatNumber(s.evicted) }))}</span>`);
  if (s?.captureFilter) parts.push(`<span class="mono">${escapeHtml(t('status.captureFilter', { filter: s.captureFilter }))}</span>`);
  if (bookmarks.size > 0) parts.push(`<span>${escapeHtml(t('status.bookmarks', { count: bookmarks.size }))}</span>`);
  if (store.skippedRows > 0) parts.push(`<span class="warn" title="${escapeHtml(t('status.sampledHelp'))}">${escapeHtml(t('status.sampled', { count: formatNumber(store.skippedRows) }))}</span>`);
  if (s && s.dropped > 0) parts.push(`<span class="warn">${escapeHtml(t('status.dropped', { count: formatNumber(s.dropped) }))}</span>`);
  parts.push('<span class="spacer"></span>');
  parts.push(
    state.npcap?.canCapture
      ? `<span>${escapeHtml(t('status.npcapOk', { version: state.npcap.installedVersion ?? state.npcap.libraryVersion ?? '' }))}</span>`
      : `<span class="warn">${escapeHtml(t('status.npcapMissing'))}</span>`,
  );
  parts.push(`<span class="${state.connected ? '' : 'warn'}">${escapeHtml(t(state.connected ? 'status.connected' : 'status.disconnected'))}</span>`);
  if (state.app) parts.push(`<span>${escapeHtml(state.app.name)} ${escapeHtml(state.app.displayVersion)}</span>`);
  ui.status.innerHTML = parts.join('');
}

function renderMessage(): void {
  ui.message.hidden = !state.message;
  ui.message.className = `message ${state.message?.kind ?? ''}`;
  ui.message.textContent = state.message?.text ?? '';
}

function renderUpload(): void {
  const u = state.upload;
  ui.upload.hidden = !u;
  if (!u) return;
  const percent = Math.round(Math.max(u.fraction, state.session?.progress ?? 0) * 100);
  ui.upload.innerHTML = `
    <div>${escapeHtml(t('file.uploading', { name: u.name, percent }))}</div>
    <progress max="100" value="${percent}"></progress>
    <button type="button" class="ghost" data-cancel>${escapeHtml(t('file.cancel'))}</button>`;
  ui.upload.querySelector<HTMLButtonElement>('[data-cancel]')!.onclick = () => u.abort();
}

function showMessage(text: string, kind: 'info' | 'error' = 'info'): void {
  state.message = { text, kind };
  renderMessage();
  if (kind === 'info') setTimeout(() => {
    if (state.message?.text === text) { state.message = null; renderMessage(); }
  }, 6000);
}

function showError(error: unknown): void {
  if (error instanceof ApiError) {
    if (error.body.npcap) {
      state.npcap = error.body.npcap;
      renderStatic();
    }
    showMessage(t(error.body.code, { detail: error.body.detail ?? '' }), 'error');
  } else {
    showMessage(t('errors.generic'), 'error');
    console.error(error);
  }
}

function applyTheme(settings: AppSettings): void {
  const dark = settings.theme === 'system' ? window.matchMedia('(prefers-color-scheme: dark)').matches : settings.theme === 'dark';
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  timeline.redraw();
}

// ---------- actions ----------

async function loadInterfaces(): Promise<void> {
  if (!state.npcap?.canCapture) return;
  try {
    const interfaces = await api.interfaces();
    for (const i of interfaces) {
      const previous = state.lastBytes.get(i.id);
      if (i.bytesReceived !== null) {
        state.activity.set(i.id, previous !== undefined && i.bytesReceived > previous);
        state.lastBytes.set(i.id, i.bytesReceived);
      }
    }
    state.interfaces = interfaces;
    if (!state.selectedInterface || !interfaces.some((i) => i.id === state.selectedInterface)) {
      state.selectedInterface = interfaces.find((i) => i.isDefault)?.id ?? interfaces[0]?.id ?? null;
    }
  } catch (error) {
    showError(error);
  }
  renderInterfaces();
  renderControls();
}

/** Packet numbers restart in every session: a new session id means a fresh list. */
function switchSession(id: string | null): void {
  if (id === null || id === state.sessionId) return;
  if (state.sessionId !== null) resetForNewSession(id);
  else store.reset(id);
  state.sessionId = id;
  void loadBookmarks();
}

async function loadBookmarks(): Promise<void> {
  try { bookmarks.replace(await api.bookmarks()); } catch { /* no session yet */ }
}

function resetForNewSession(id: string | null = null): void {
  list.clear();
  store.reset(id);
  playback.reset();
  state.selectedConnection = null;
  state.selectedPacket = null;
  state.packet = null;
  connections.select(null, false);
  connections.set([]);
  arrows.setConnection(null, []);
  onion.show(null);
  setExplain(null);
  bookmarks.replace([]);
}

async function startLive(): Promise<void> {
  if (!state.selectedInterface) return;
  if (!(await captureFilter.ensureValid())) {
    showMessage(t('captureFilter.invalid', { detail: '' }), 'error');
    return;
  }
  resetForNewSession();
  try {
    state.session = await api.startLive(state.selectedInterface, captureFilter.value);
    state.sessionId = state.session.id;
  } catch (error) {
    showError(error);
  }
  renderControls();
  renderStatus();
}

async function openFile(file: File): Promise<void> {
  resetForNewSession();
  const upload = uploadCaptureFile(file, (fraction) => {
    if (state.upload) { state.upload.fraction = fraction; renderUpload(); }
  });
  state.upload = { name: file.name, abort: upload.abort, fraction: 0 };
  renderUpload();
  renderControls();
  try {
    const status = await upload.done;
    state.session = status;
    showMessage(t('file.done', { name: file.name, count: formatNumber(status.packets) }));
    // The live batches may still be in flight: load the final connection list once.
    store.upsertConnections(await api.connections());
    await loadBookmarks(); // .pwsession bookmarks and pcapng packet comments (G4)
    if (status.truncated) showMessage(t('file.truncated'), 'error');
  } catch (error) {
    if (error instanceof ApiError && error.status === 499) showMessage(t('file.cancelled'));
    else showError(error);
  } finally {
    state.upload = null;
    renderUpload();
    renderControls();
    renderStatus();
  }
}

// ---------- selection, tabs, filter ----------

function renderTabs(): void {
  ui.tabs.innerHTML = TABS.map(
    (tab, i) => `<button type="button" role="tab" class="tab ${tab === state.tab ? 'active' : ''}" data-tab="${tab}" aria-selected="${tab === state.tab}"
      title="Ctrl+${i + 1}">${escapeHtml(t(`tabs.${tab}`))}</button>`,
  ).join('');
}

function showTab(tab: Tab): void {
  state.tab = tab;
  renderTabs();
  document.querySelectorAll<HTMLElement>('[data-page]').forEach((page) => { page.hidden = page.dataset.page !== tab; });
}

function setExplain(subject: ExplainSubject | null): void {
  state.explain = subject;
  renderExplainPanel(ui.explain, subject);
}

/** Shows packet `n` in the onion/hex view; `from` says which view the click came from. */
async function selectPacket(n: number, from: 'list' | 'arrows' | 'timeline'): Promise<void> {
  state.selectedPacket = n;
  if (from !== 'list') list.reveal(n);
  if (from !== 'arrows') arrows.selectPacket(n);
  const row = list.row(n);
  try {
    const packet = await api.packet(n);
    if (state.selectedPacket !== n) return;
    state.packet = packet;
    onion.show(packet, row?.notes ?? []);
    if (from !== 'arrows') setExplain({ kind: 'packet', row: row ?? { proto: packet.layers.at(-1)?.displayName ?? '', notes: [] }, layers: packet.layers });
    // Picking a packet in the list selects its connection for the arrow diagram too.
    if (from === 'list' && row?.conn && row.conn !== state.selectedConnection) void selectConnection(row.conn, false);
  } catch (error) {
    showError(error);
  }
}

async function selectConnection(key: string, switchTab = true): Promise<void> {
  state.selectedConnection = key;
  connections.select(key, false);
  const info = store.connections.get(key);
  if (info) setExplain({ kind: 'connection', connection: info });
  if (switchTab && state.tab !== 'arrows') showTab('arrows');
  arrows.setConnection(info ?? null, store.events.get(key) ?? []);
  // Live batches can be sampled under load (H1): fetch the complete event list once.
  try {
    const events = await api.events(key);
    if (state.selectedConnection !== key) return;
    store.setConnectionEvents(key, events);
  } catch (error) {
    showError(error);
  }
}

function applyFilter(text: string): void {
  state.filterText = text;
  const parsed = parseFilter(text);
  ui.filter.classList.toggle('invalid', !parsed.ok);
  ui.filter.classList.toggle('active', parsed.ok && !parsed.empty);
  if (!parsed.ok) {
    ui.filter.title = `${t(parsed.error, { token: parsed.token })} — ${t('filter.help')}`;
    return;
  }
  ui.filter.title = t('filter.help');
  state.filter = parsed.empty ? null : parsed.test;
  const test = parsed.test;
  list.setFilter(parsed.empty ? null : (row) => test(rowTarget(row, rowContext(row))));
  renderConnections();
}

/** Application (A5) and bookmark (G4) of a row, which the row itself doesn't carry. */
function rowContext(row: PacketRow): { app: string | null; bookmarked: boolean } {
  return {
    app: row.conn ? store.connections.get(row.conn)?.app ?? null : null,
    bookmarked: bookmarks.has('packet', row.n),
  };
}

function renderConnections(): void {
  const all = [...store.connections.values()];
  const filter = state.filter;
  connections.set(filter ? all.filter((c) => filter(connectionTarget(c, bookmarks.has('connection', c.key)))) : all);
}

// ---------- bookmarks and notes (G4) ----------

function bookmarkLabel(b: Bookmark): string {
  if (b.kind === 'packet') {
    const row = list.row(Number(b.target));
    return `${t('bookmarks.packet', { n: b.target })}${row ? ` · ${row.proto} ${row.info}` : ''}`;
  }
  const c = store.connections.get(b.target);
  return c ? displayName(c) : b.target;
}

/** B: bookmark the selected packet (else the selected connection), or remove the bookmark. */
async function toggleBookmark(): Promise<void> {
  const kind = state.selectedPacket !== null && state.tab !== 'arrows' || state.selectedConnection === null ? 'packet' : 'connection';
  const target = kind === 'packet' ? state.selectedPacket : state.selectedConnection;
  if (target === null) return;
  const existing = bookmarks.get(kind, target);
  if (existing) {
    await removeBookmark(existing);
    showMessage(t('bookmarks.removed'));
    return;
  }
  const created = await saveBookmark(kind, String(target), '');
  if (created) {
    showMessage(t('bookmarks.added'));
    bookmarkPanel.edit(created.id);
  }
}

async function saveBookmark(kind: Bookmark['kind'], target: string, note: string): Promise<Bookmark | null> {
  try {
    const saved = await api.setBookmark(kind, target, note);
    bookmarks.upsert(saved);
    return saved;
  } catch (error) {
    showError(error);
    return null;
  }
}

async function removeBookmark(b: Bookmark): Promise<void> {
  try {
    await api.removeBookmark(b.id);
    bookmarks.remove(b.id);
  } catch (error) {
    showError(error);
  }
}

// ---------- save / export (A3, G4) ----------

function openSave(): void {
  if (ui.save.disabled) return;
  const filtered = state.filter ? list.visibleRows() : null;
  const selected = state.selectedConnection ? store.connections.get(state.selectedConnection) : undefined;
  openSaveDialog(ui.saveDialog, {
    packets: state.session?.packets ? state.session.packets - (state.session.evicted ?? 0) : 0,
    filteredCount: filtered ? filtered.length : null,
    connectionName: selected ? displayName(selected) : null,
    bookmarks: bookmarks.size,
    exportPackets: async (format, scope: ExportScope) => {
      const body = {
        format,
        ranges: scope === 'filtered' && filtered ? toRanges(filtered.map((r) => r.n)) : null,
        connection: scope === 'connection' ? state.selectedConnection : null,
      };
      await run(() => download('/api/export', body, `capture.${format}`));
    },
    saveSession: () => run(() => download('/api/session/save', {}, 'capture.pwsession')),
  });
}

async function run(work: () => Promise<string>): Promise<void> {
  try {
    const name = await work();
    showMessage(t('save.done', { name }));
  } catch (error) {
    showError(error);
    throw error;
  }
}

function syncPlayhead(): void {
  const replaying = !playback.following;
  list.setPlayhead(replaying ? playback.position : null);
  arrows.setPlayhead(playback.position, playback.following);
}

// ---------- wiring ----------

ui.iface.addEventListener('change', () => { state.selectedInterface = ui.iface.value; });
ui.refresh.addEventListener('click', () => void loadInterfaces());
ui.start.addEventListener('click', () => void startLive());
ui.pause.addEventListener('click', async () => {
  try {
    state.session = state.session?.state === 'paused' ? await api.resume() : await api.pause();
  } catch (error) { showError(error); }
  renderControls();
  renderStatus();
});
ui.stop.addEventListener('click', async () => {
  try { state.session = await api.stop(); } catch (error) { showError(error); }
  renderControls();
  renderStatus();
});
ui.open.addEventListener('click', () => ui.file.click());
ui.save.addEventListener('click', () => openSave());
ui.file.addEventListener('change', () => {
  const file = ui.file.files?.[0];
  ui.file.value = '';
  if (file) void openFile(file);
});
ui.settings.addEventListener('click', () => {
  if (state.settings) void openSettingsDialog(ui.dialog, state.settings, onSettingsChanged, onUpdateStatus);
});

ui.tabs.addEventListener('click', (e) => {
  const button = (e.target as HTMLElement).closest<HTMLElement>('[data-tab]');
  if (button) showTab(button.dataset.tab as Tab);
});
let filterTimer: number | undefined;
ui.filter.addEventListener('input', () => {
  clearTimeout(filterTimer);
  filterTimer = window.setTimeout(() => applyFilter(ui.filter.value), 150);
});
ui.presets.addEventListener('change', () => {
  ui.filter.value = ui.presets.value;
  ui.presets.value = '';
  applyFilter(ui.filter.value);
});
ui.themeToggle.addEventListener('click', () => void toggleTheme());
ui.help.addEventListener('click', () => openShortcutsDialog(ui.helpDialog));

store.onChange((what) => {
  if (what === 'connections' || what === 'reset') renderConnections();
  if ((what === 'events' || what === 'connections') && state.selectedConnection) {
    arrows.setConnection(store.connections.get(state.selectedConnection) ?? null, store.events.get(state.selectedConnection) ?? []);
  }
});
playback.onChange(syncPlayhead);
let lastStepPacket: number | null = null;
playback.onChange(() => {
  // Stepping/scrubbing selects the packet at the playhead so the onion follows along.
  if (playback.following || playback.playing) return;
  const row = list.rowAt(playback.position);
  if (row && row.n !== lastStepPacket) {
    lastStepPacket = row.n;
    void selectPacket(row.n, 'timeline');
  }
});
const frame = () => {
  playback.tick();
  requestAnimationFrame(frame);
};
requestAnimationFrame(frame);

// G6 — keyboard shortcuts.
window.addEventListener('keydown', (e) => {
  const target = e.target as HTMLElement;
  const typing = target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement;
  if (document.querySelector('dialog[open]') && e.key !== 'Escape') return;
  const action = matchShortcut(e, typing);
  if (!action) return;
  // Arrow keys inside the packet/connection lists move the selection instead.
  if ((action === 'stepBack' || action === 'stepForward') && target.closest('.pl-viewport, .cl-body')) return;
  e.preventDefault();
  switch (action) {
    case 'captureToggle': {
      const running = state.session?.state === 'running' || state.session?.state === 'paused';
      if (running) ui.stop.click();
      else if (!ui.start.disabled) ui.start.click();
      break;
    }
    case 'openFile': ui.open.click(); break;
    case 'save': openSave(); break;
    case 'bookmark': void toggleBookmark(); break;
    case 'playPause': playback.toggle(); break;
    case 'stepBack': timeline.stepBack(); break;
    case 'stepForward': timeline.stepForward(); break;
    case 'goLive': playback.goLive(); break;
    case 'focusFilter': ui.filter.focus(); ui.filter.select(); break;
    case 'clearFilter':
      if (target === ui.filter || state.filterText) { ui.filter.value = ''; applyFilter(''); ui.filter.blur(); }
      break;
    case 'zoomIn': arrows.zoom(1); break;
    case 'zoomOut': arrows.zoom(-1); break;
    case 'toggleTheme': void toggleTheme(); break;
    case 'help': openShortcutsDialog(ui.helpDialog); break;
    default: {
      const index = Number(action.slice(3)) - 1;
      if (TABS[index]) showTab(TABS[index]);
    }
  }
});

/** G3: dark → light → follow the system → dark. Saved like every other setting. */
async function toggleTheme(): Promise<void> {
  if (!state.settings) return;
  const order = ['dark', 'light', 'system'] as const;
  const next = order[(order.indexOf(state.settings.theme) + 1) % order.length];
  try {
    onSettingsChanged(await api.saveSettings({ ...state.settings, theme: next }));
    showMessage(t('theme.now', { theme: t(`settings.themes.${next}`) }));
  } catch (error) {
    showError(error);
  }
}

// Drag-and-drop anywhere in the window (A2).
let dragDepth = 0;
window.addEventListener('dragenter', (e) => { e.preventDefault(); dragDepth++; ui.drop.hidden = false; });
window.addEventListener('dragleave', () => { dragDepth = Math.max(0, dragDepth - 1); if (dragDepth === 0) ui.drop.hidden = true; });
window.addEventListener('dragover', (e) => e.preventDefault());
window.addEventListener('drop', (e) => {
  e.preventDefault();
  dragDepth = 0;
  ui.drop.hidden = true;
  const file = e.dataTransfer?.files?.[0];
  if (file && !state.upload) void openFile(file);
});

function onUpdateStatus(status: UpdateStatus): void {
  state.update = status;
  renderUpdateDialog(ui.updateDialog, status);
  ui.dialog.dispatchEvent(new CustomEvent('update-status', { detail: status }));
}

function onSettingsChanged(next: AppSettings): void {
  state.settings = next;
  setLanguage(next.language);
  applyTheme(next);
  list.setLimit(next.uiPacketListLimit);
}

onLanguageChange(() => {
  renderStatic();
  if (state.update) renderUpdateDialog(ui.updateDialog, state.update);
});
window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => {
  if (state.settings) applyTheme(state.settings);
});

// ---------- start-up ----------

async function boot(): Promise<void> {
  try {
    const [app, settings, npcap] = await Promise.all([api.app(), api.settings(), api.npcap()]);
    state.app = app;
    state.npcap = npcap;
    document.title = app.name;
    ui.appName.textContent = app.name;
    onSettingsChanged(settings);
    captureFilter.set(settings.captureFilter);
  } catch (error) {
    showError(error);
  }
  renderStatic();

  // Reloading the page keeps the current session: fetch the most recent packets.
  try {
    const current = await api.session();
    state.session = current;
    state.sessionId = current.id;
    if (current.packets > 0) {
      const limit = Math.min(state.settings?.uiPacketListLimit ?? 5000, 5000);
      list.total = current.packets;
      const rows = await api.packets(Math.max(1, current.packets - limit + 1), limit);
      list.append(rows);
      store.addRows(rows);
      if (rows.length) { playback.extend(rows[0].t); playback.extend(rows[rows.length - 1].t); }
      store.upsertConnections(await api.connections());
      await loadBookmarks();
    }
    renderControls();
    renderStatus();
  } catch (error) {
    showError(error);
  }

  void connectLive({
    onPackets: (batch) => {
      switchSession(batch.sessionId);
      list.append(batch.rows);
      store.addRows(batch.rows, batch.skipped ?? 0);
      const last = batch.rows[batch.rows.length - 1];
      if (batch.rows.length) {
        playback.extend(batch.rows[0].t);
        playback.extend(last.t);
      }
    },
    onEvents: (batch) => {
      switchSession(batch.sessionId);
      store.addEvents(batch.events, batch.skipped ?? 0);
    },
    onConnections: (batch) => {
      switchSession(batch.sessionId);
      store.upsertConnections(batch.connections);
    },
    onStatus: (status) => {
      switchSession(status.id);
      state.session = status;
      list.total = status.packets;
      timeline.setLive(status.sourceKind === 'live' && (status.state === 'running' || status.state === 'paused'));
      if (status.state === 'failed' && status.errorCode) showMessage(t(status.errorCode, { detail: status.errorDetail ?? '' }), 'error');
      renderControls();
      renderStatus();
      if (state.upload) renderUpload();
    },
    onUpdate: onUpdateStatus,
    onConnectionChange: (connected) => {
      state.connected = connected;
      renderStatus();
    },
  }).catch(() => {
    state.connected = false;
    renderStatus();
  });

  // The desktop shell already ran the start-up version check; show its result (or "What's new").
  api.update().then(onUpdateStatus).catch(() => undefined);

  await loadInterfaces();
  // Refresh the activity indicators while idle.
  setInterval(() => {
    if (state.session?.state !== 'running' && !document.hidden) void loadInterfaces();
  }, 3000);
}

void boot();
