// PackWhisper web UI. Stage 1: interface picker, live capture, file open, packet list.
// Stage 4: window layout (connections | tabbed views | "Bu ne demek?"), arrow diagram (C1),
// packet onion + hex (C2, C9), display filter (G1), timeline (G2), theme (G3), shortcuts (G6).
// Stage 5: capture filter (A4), applications (A5), ring buffer status (A6), export (A3),
// bookmarks, notes and session files (G4).
// Stage 6: professional UI — menu bar (P12), context menus (P13), Ctrl+K palette (P14),
// resizable panels (P15), start screen and recent files (P16), accessibility and UI zoom (P17),
// coloring rules (P9) and a column editor (P10).
import './styles/app.css';
import { api, ApiError, download, uploadCaptureFile } from './api';
import { BookmarkSet, toRanges } from './bookmarks';
import { BookmarkPanel } from './views/bookmarkPanel';
import { CaptureFilterBox } from './views/captureFilter';
import { FileTabs } from './fileTabs';
import { openCaptureWizard } from './views/captureWizardDialog';
import { packetRowsToTable, toCsv, toJson } from './tableExport';
import { askFilterName, openSavedFilters, withSavedFilter } from './views/filterDialogs';
import { printReport } from './report';
import { templatePatch } from './profileTemplates';
import { openProfileDialog } from './views/profileDialog';
import { openDiffDialog } from './views/diffDialog';
import { AlertEngine, type AlertHit } from './alerts';
import { openAlertsDialog } from './views/alertsDialog';
import { openSaveDialog, type ExportScope } from './views/saveDialog';
import { connectLive } from './live';
import { onLanguageChange, setLanguage, t } from './i18n';
import { escapeHtml, formatBytes, formatNumber } from './format';
import { PacketList } from './views/packetList';
import { openFolderDialog } from './views/folderDialog';
import { byteSnapshot, liveNow } from './liveNow';
import { ConnectionList, displayName } from './views/connectionList';
import { ArrowDiagram } from './views/arrowDiagram';
import { OnionView } from './views/onionView';
import { renderExplainPanel, type ExplainSubject } from './views/explainPanel';
import { Timeline } from './views/timeline';
import { openShortcutsDialog } from './views/shortcutsDialog';
import { SessionStore } from './store';
import { Playback } from './playback';
import { connectionTarget, parseFilter, PRESET_FILTERS, rowTarget, type FilterTarget } from './filter';
import { matchShortcut, setShortcutOverrides } from './shortcuts';
import { renderNpcapBanner } from './views/npcapBanner';
import { openSettingsDialog } from './views/settingsDialog';
import { renderUpdateDialog } from './views/updateDialog';
import { CommandRegistry, type Command, type MenuEntry } from './commands';
import { MenuBar } from './views/menuBar';
import { showMenu } from './views/menu';
import { openCommandPalette } from './views/commandPalette';
import { openColumnDialog } from './views/columnDialog';
import { openColoringDialog } from './views/coloringDialog';
import { renderStartScreen } from './views/startScreen';
import { openDemoDialog } from './views/demoDialog';
import { startTour, tourSeen } from './tour';
import { openJourneyDialog } from './views/journeyDialog';
import { compileRules, DEFAULT_RULES, safeColor } from './coloring';
import { allFields, fieldId } from './onion';
import { DEFAULT_COLUMNS, type ColumnSetting } from './columns';
import { applyLayout, clampLayout, DEFAULT_LAYOUT, makeSplitter, type Layout } from './layout';
import { icon } from './icons';
import { ChartsView } from './views/chartsView';
import { LabView } from './views/labView';
import { ToolsView } from './views/toolsView';
import { LearnView } from './views/learnView';
import { loadGlossary } from './glossary';
import { AnalysisView, SECTIONS, STATS_KINDS } from './views/analysisView';
import type { Section, StatsKind } from './views/analysisView';
import { openFollowStream } from './views/followStreamDialog';
import { MapView } from './views/mapView';
import { GraphView } from './views/graphView';
import { buildGraph } from './graph';
import { FrameMonitor, isReduced, perfSettings } from './perf';
import { makeGif, safeFileName, saveBlob, savePng, saveSvg } from './exportImage';
import { setPalette, theme } from './views/chartKit';
import type { AppInfo, AppSettings, Bookmark, RecentFile, SavedFilter, CaptureInterface, NpcapStatus, PacketDetail, PacketRow, SessionStatus, UpdateStatus } from './types';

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
/** Tabs whose content arrives in later stages (F/N in stage 8). */
const LATER: Partial<Record<Tab, string>> = {};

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
let appMode: (typeof MODES)[number] = 'live';

document.querySelector<HTMLDivElement>('#app')!.innerHTML = `
  <a class="skip-link" href="#packets-page" data-skip></a>
  <div class="menubar-host" data-menubar aria-label=""></div>
  <header class="topbar">
    <div class="brand"><img alt="" src="/branding/logo.svg" width="28" height="28" /><span data-app-name>PackWhisper</span></div>
    <nav class="modes" data-modes aria-label=""></nav>
    <div class="capture-controls">
      <select data-interface aria-label="interface"></select>
      <button type="button" class="ghost icon" data-refresh>${icon('refresh', 14)}</button>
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
    <button type="button" class="ghost icon" data-help>${icon('keyboard', 14)}</button>
    <button type="button" class="ghost icon" data-settings>${icon('settings', 14)}</button>
  </header>
  <section class="banner" data-npcap hidden></section>
  <div class="message" data-message hidden></div>
  <main class="lab-host" data-lab hidden></main>
  <main class="lab-host tools-host" data-tools hidden></main>
  <main class="lab-host learn-host" data-learn hidden></main>
  <main class="workspace">
    <aside class="left-panel" data-connections></aside>
    <div class="splitter" data-split-left></div>
    <section class="center">
      <nav class="file-tabs" data-file-tabs role="tablist" hidden></nav>
      <nav class="tabs" data-tabs role="tablist"></nav>
      <div class="tab-pages">
        <section class="tab-page list-host" id="packets-page" data-page="packets" data-list></section>
        <div class="start-host" data-start-screen hidden></div>
        <section class="tab-page" data-page="arrows" data-arrows hidden></section>
        <section class="tab-page" data-page="onion" data-onion hidden></section>
        <section class="tab-page" data-page="charts" data-charts hidden></section>
        <section class="tab-page" data-page="map" data-map hidden></section>
        <section class="tab-page" data-page="graph" data-graph hidden></section>
        <section class="tab-page" data-page="analyses" data-analyses hidden></section>
      </div>
    </section>
    <div class="splitter" data-split-right></div>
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
  <dialog data-small-dialog></dialog>
  <dialog data-tools-dialog></dialog>
  <dialog data-palette></dialog>`;

const $ = <T extends HTMLElement>(selector: string) => document.querySelector<T>(selector)!;
const ui = {
  lab: $('[data-lab]'),
  toolsHost: $('[data-tools]'),
  learnHost: $('[data-learn]'),
  menubar: $('[data-menubar]'),
  skip: $('[data-skip]'),
  startHost: $('[data-start-screen]'),
  workspace: $('.workspace'),
  timelineHost: $('[data-timeline]'),
  splitLeft: $('[data-split-left]'),
  splitRight: $('[data-split-right]'),
  tools: $<HTMLDialogElement>('[data-tools-dialog]'),
  palette: $<HTMLDialogElement>('[data-palette]'),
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
  fileTabs: $('[data-file-tabs]'),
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
connections.onFollow = (name) => {
  ui.filter.value = name ? `app:${name.replace(/\.exe$/i, '')}` : '';
  applyFilter(ui.filter.value);
};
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
const charts = new ChartsView($('[data-charts]'), {
  connection: () => (state.selectedConnection ? store.connections.get(state.selectedConnection) ?? null : null),
  events: (key) => store.events.get(key) ?? [],
  throughput: (connection) => api.throughput(connection),
  protocols: () => api.protocols(),
  fields: (numbers, keys) => api.fields(numbers, keys),
  playhead: () => (playback.following ? null : playback.position),
});
const lab = new LabView($('[data-lab]'));
const toolsView = new ToolsView($('[data-tools]'));
const learnView = new LearnView($('[data-learn]'), (mode) => setAppMode(mode));
learnView.capture = {
  rows: () => list.allRows(),
  context: rowContext,
  show: (filter) => { setAppMode(state.session?.sourceKind === 'live' ? 'live' : 'file'); showTab('packets'); useFilter(filter); },
};
const analyses = new AnalysisView($('[data-analyses]'), {
  selectedConnection: () => state.selectedConnection,
  packetRows: () => list.allRows(),
  gotoPacket: (n) => { showTab('packets'); void selectPacket(n, 'list'); },
  gotoConnection: (key) => { void selectConnection(key, true); },
  applyFilter: (text) => { showTab('packets'); useFilter(text); },
  showChartsApps: () => { showTab('charts'); charts.showApps(); },
  message: (text, kind) => showMessage(text, kind),
});
const worldMap = new MapView($('[data-map]'), () => api.geoMap());
const networkGraph = new GraphView($('[data-graph]'), () => buildGraph([...store.connections.values()], {
  selfLabel: t('graph.self'), unknownApp: t('graph.unknownApp'), maxServers: perfSettings(perfReduced).maxGraphServers,
}));
let perfReduced = false;
let perfAuto = false;
const bookmarks = new BookmarkSet();
const captureFilter = new CaptureFilterBox($('[data-capture-filter]'), ui.smallDialog, (text) => showMessage(text, 'error'));
captureFilter.rows = () => list.allRows();
captureFilter.saved = () => state.settings?.savedFilters ?? [];
captureFilter.onSavedChange = (next) => { void persist({ savedFilters: next }); };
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

// ---------- professional UI (stage 6) ----------

const commands = new CommandRegistry();
let rules = compileRules(DEFAULT_RULES);
let columnSettings: ColumnSetting[] = [...DEFAULT_COLUMNS];
let layout: Layout = { ...DEFAULT_LAYOUT };
let saveTimer: number | undefined;

list.setHooks({
  app: (row) => (row.conn ? store.connections.get(row.conn)?.app ?? null : null),
  loadFields: (numbers, keys) => api.fields(numbers, keys),
  colorOf: (row) => (state.settings?.colorRows === false ? null : safeColor(rules.colorOf(rowTarget(row, rowContext(row))) ?? '')),
  onContextMenu: (row, x, y) => showMenu(packetMenu(row), x, y, { label: t('packets.no'), returnFocus: null }),
  onColumnsChange: (columns) => { columnSettings = columns; void persist({ packetColumns: columns }); },
  onHeaderMenu: (x, y) => showMenu([cmd('columns'), cmd('coloring')], x, y),
});

/** Saves part of the settings (debounced, so dragging a splitter doesn't write on every move). */
function persist(patch: Partial<AppSettings>, immediate = true): Promise<void> {
  if (!state.settings) return Promise.resolve();
  state.settings = { ...state.settings, ...patch };
  clearTimeout(saveTimer);
  const send = async () => {
    try { state.settings = await api.saveSettings(state.settings!); } catch (error) { showError(error); }
  };
  if (immediate) return send();
  saveTimer = window.setTimeout(() => void send(), 400);
  return Promise.resolve();
}

function saveShortcuts(map: Record<string, string>): void { void persist({ shortcutOverrides: map }); }

function applySettingsToUi(s: AppSettings): void {
  setShortcutOverrides(s.shortcutOverrides);
  columnSettings = s.packetColumns && s.packetColumns.length ? s.packetColumns : [...DEFAULT_COLUMNS];
  list.setColumns(columnSettings);
  rules = compileRules(s.coloringRules ?? DEFAULT_RULES);
  alerts.setRules(s.alertRules ?? []);
  list.refresh();
  layout = clampLayout(s.layout);
  applyLayout(ui.workspace, ui.timelineHost, layout);
  const scale = Math.min(2, Math.max(0.8, s.uiScale || 1));
  document.documentElement.style.setProperty('--ui-scale', String(scale));
}

function setLayout(next: Layout, immediate = true): void {
  layout = clampLayout(next);
  applyLayout(ui.workspace, ui.timelineHost, layout);
  void persist({ layout }, immediate);
}

makeSplitter(ui.splitLeft, 'left', () => layout.leftWidth, (w) => setLayout({ ...layout, leftWidth: w }, false), () => void persist({ layout }));
makeSplitter(ui.splitRight, 'right', () => layout.rightWidth, (w) => setLayout({ ...layout, rightWidth: w }, false), () => void persist({ layout }));

function setUiScale(scale: number): void {
  const next = Math.round(Math.min(2, Math.max(0.8, scale)) * 100) / 100;
  document.documentElement.style.setProperty('--ui-scale', String(next));
  void persist({ uiScale: next });
  showMessage(t('view.scale', { percent: Math.round(next * 100) }));
}

function openPalette(initial: string): void {
  openCommandPalette(ui.palette, {
    commands: () => commands.all().filter((c) => !c.id.startsWith('recent.')),
    connections: () => [...store.connections.values()].map((c) => ({ key: c.key, label: displayName(c), detail: `${c.client.address}:${c.client.port} → ${c.server.address}:${c.server.port}` })),
    goToPacket: (n) => {
      if (!list.row(n)) { showMessage(t('packets.notInList', { n }), 'error'); return false; }
      showTab('packets');
      void selectPacket(n, 'timeline');
      return true;
    },
    selectConnection: (key) => void selectConnection(key),
  }, initial);
}

/** P16: the start screen replaces the empty packet list until something is loaded. */
function renderStart(): void {
  const empty = state.tab === 'packets' && (state.session?.packets ?? 0) === 0 && state.upload === null && state.session?.state !== 'running';
  ui.startHost.hidden = !empty;
  if (!empty) return;
  renderStartScreen(ui.startHost, state.settings?.recentFiles ?? [], {
    startCapture: () => ui.start.click(),
    openFile: () => void chooseFile(),
    openRecent: (f: RecentFile) => { if (f.path) void openPathFile(f.path); },
    clearRecent: () => void clearRecent(),
    openDemo: () => void showDemos(),
    canCapture: () => !ui.start.disabled,
  });
}

function cmd(id: string): Command {
  return commands.get(id)!;
}

async function copyText(text: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(text);
    showMessage(t('ctx.copied'));
  } catch {
    showMessage(t('errors.generic'), 'error');
  }
}

function useFilter(text: string): void {
  ui.filter.value = text;
  applyFilter(text);
  showMessage(t('ctx.filterApplied', { filter: text }));
}

function packetSummary(row: PacketRow): string {
  return [row.n, row.src, row.dst, row.proto, row.len, row.info].join('\t');
}

// ----- stage 8: analyses (F, N) and statistics (P6-P8) -----
function openAnalysis(section: Section, stats?: StatsKind): void {
  showTab('analyses');
  analyses.show(section, stats);
}

/** The connection "Follow stream" works on: the selected packet's, else the selected connection. */
function followTarget(): string | null {
  const row = state.selectedPacket !== null ? list.row(state.selectedPacket) : undefined;
  const key = row?.conn ?? state.selectedConnection;
  const info = key ? store.connections.get(key) : undefined;
  return info && (info.transport === 'tcp' || info.transport === 'udp') ? info.key : null;
}

async function followStream(key = followTarget()): Promise<void> {
  const info = key ? store.connections.get(key) : undefined;
  if (!key || !info) return;
  await openFollowStream(ui.dialog, key, `${displayName(info)} (${info.transport.toUpperCase()})`);
}

// ----- commands (one registry feeds menus, palette and shortcuts) -----
function registerCommands(): void {
  const tabCommands: Command[] = TABS.map((tab, i) => ({
    id: `tab.${tab}`, label: 'cmd.tab', keys: `Ctrl+${i + 1}`, icon: 'file', keywords: tab, run: () => showTab(tab),
    text: () => (LATER[tab] ? t('cmd.later', { name: t(`tabs.${tab}`) }) : t('cmd.tab', { name: t(`tabs.${tab}`) })),
  }));
  commands.add(...tabCommands);
  commands.add(
    { id: 'captureWizard', label: 'cmd.captureWizard', icon: 'start', run: () => openCaptureWizard(ui.smallDialog, state.interfaces, state.selectedInterface, (id, plan) => void startWizardCapture(id, plan)), enabled: () => !ui.start.disabled, keywords: 'sihirbaz wizard yakala capture başlat' },
    { id: 'open', label: 'cmd.open', keys: 'Ctrl+O', icon: 'open', run: () => void chooseFile(), enabled: () => state.upload === null, keywords: 'dosya file pcap yükle' },
    { id: 'folderSummary', label: 'cmd.folderSummary', icon: 'open', run: () => openFolderDialog(ui.smallDialog, (p, r) => api.folderSummary(p, r)), keywords: 'klasör folder dizin özet summary pcap toplu' },
    { id: 'tlsKeys', label: 'cmd.tlsKeys', icon: 'open', run: () => void loadTlsKeys(), keywords: 'tls ssl anahtar key log sslkeylogfile şifre çöz decrypt' },
    { id: 'report', label: 'cmd.report', icon: 'export', run: () => void makeReport(), enabled: () => !ui.save.disabled, keywords: 'rapor report pdf yazdır print' },
    { id: 'save', label: 'cmd.save', keys: 'Ctrl+S', icon: 'save', run: () => openSave(), enabled: () => !ui.save.disabled, keywords: 'export dışa aktar pcapng oturum' },
    { id: 'settings', label: 'cmd.settings', icon: 'settings', run: () => ui.settings.click(), keywords: 'ayarlar preferences' },
    { id: 'profiles', label: 'cmd.profiles', icon: 'settings', run: () => openProfileDialog(ui.tools, applyTemplate), keywords: 'profil şablon ev kafe wifi network profile template' },
    { id: 'alerts', label: 'cmd.alerts', icon: 'info', run: () => openAlertsDialog(ui.tools, state.settings?.alertRules ?? [], alertHistory, (n) => void selectPacket(n, 'timeline'), (r) => { void persist({ alertRules: r }); alerts.setRules(r); }), keywords: 'alarm uyarı bildirim alert' },
    { id: 'diff', label: 'cmd.diff', keys: 'D', icon: 'copy', run: () => void compareWithBase(), enabled: () => state.selectedPacket !== null, keywords: 'karşılaştır compare diff fark' },
    { id: 'markPacket', label: 'cmd.markPacket', keys: 'M', icon: 'bookmark', run: () => markSelected(), enabled: () => state.selectedPacket !== null, keywords: 'işaretle mark renk boya' },
    { id: 'nextMark', label: 'cmd.nextMark', keys: 'N', run: () => gotoMark(1), enabled: () => list.flaggedCount() > 0 },
    { id: 'prevMark', label: 'cmd.prevMark', keys: 'Shift+N', run: () => gotoMark(-1), enabled: () => list.flaggedCount() > 0 },
    { id: 'timeRef', label: 'cmd.timeRef', keys: 'T', icon: 'timeline', run: () => setTimeReference(), enabled: () => state.selectedPacket !== null || list.hasTimeRef(), keywords: 'zaman referans time reference delta fark' },
    { id: 'bookmark', label: 'cmd.bookmark', keys: 'B', icon: 'bookmark', run: () => void toggleBookmark(), enabled: () => state.selectedPacket !== null || state.selectedConnection !== null, keywords: 'yer işareti not star' },
    { id: 'focusFilter', label: 'cmd.focusFilter', keys: 'Ctrl+F', icon: 'filter', run: () => { ui.filter.focus(); ui.filter.select(); } },
    { id: 'clearFilter', label: 'cmd.clearFilter', keys: 'Esc', run: () => { ui.filter.value = ''; applyFilter(''); }, enabled: () => state.filterText !== '' },
    { id: 'copyRow', label: 'cmd.copyRow', icon: 'copy', run: () => { const r = state.selectedPacket !== null ? list.row(state.selectedPacket) : undefined; if (r) void copyText(packetSummary(r)); }, enabled: () => state.selectedPacket !== null && !!list.row(state.selectedPacket) },
    { id: 'gotoPacket', label: 'cmd.gotoPacket', run: () => openPalette('#'), keywords: 'git numara' },
    { id: 'palette', label: 'cmd.palette', keys: 'Ctrl+K', icon: 'command', run: () => openPalette('') },
    { id: 'shortcuts', label: 'cmd.shortcuts', keys: '?', icon: 'keyboard', run: () => openShortcutsDialog(ui.helpDialog, saveShortcuts), keywords: 'help yardım kısayol' },
    { id: 'start', label: 'cmd.start', keys: 'Ctrl+E', icon: 'start', run: () => ui.start.click(), enabled: () => !ui.start.disabled, keywords: 'capture yakala başlat' },
    { id: 'pause', label: 'cmd.pause', icon: 'pause', run: () => ui.pause.click(), enabled: () => !ui.pause.disabled },
    { id: 'stop', label: 'cmd.stop', keys: 'Ctrl+E', icon: 'stop', run: () => ui.stop.click(), enabled: () => !ui.stop.disabled },
    { id: 'refresh', label: 'cmd.refresh', icon: 'refresh', run: () => void loadInterfaces() },
    { id: 'toggleLeft', label: 'cmd.toggleLeft', keys: 'Ctrl+B', icon: 'panelLeft', run: () => setLayout({ ...layout, leftVisible: !layout.leftVisible }), checked: () => layout.leftVisible },
    { id: 'toggleRight', label: 'cmd.toggleRight', keys: 'Ctrl+Shift+B', icon: 'panelRight', run: () => setLayout({ ...layout, rightVisible: !layout.rightVisible }), checked: () => layout.rightVisible },
    { id: 'toggleTimeline', label: 'cmd.toggleTimeline', icon: 'timeline', run: () => setLayout({ ...layout, timelineVisible: !layout.timelineVisible }), checked: () => layout.timelineVisible },
    { id: 'resetLayout', label: 'cmd.resetLayout', run: () => { setLayout({ ...DEFAULT_LAYOUT }); showMessage(t('view.layoutReset')); } },
    { id: 'theme', label: 'cmd.theme', keys: 'Ctrl+Shift+L', icon: 'theme', run: () => void toggleTheme(), keywords: 'koyu açık dark light' },
    { id: 'uiZoomIn', label: 'cmd.uiZoomIn', keys: 'Ctrl+=', icon: 'zoomIn', run: () => setUiScale((state.settings?.uiScale ?? 1) + 0.1), keywords: 'büyüt zoom dpi' },
    { id: 'uiZoomOut', label: 'cmd.uiZoomOut', keys: 'Ctrl+-', icon: 'zoomOut', run: () => setUiScale((state.settings?.uiScale ?? 1) - 0.1), keywords: 'küçült zoom dpi' },
    { id: 'uiZoomReset', label: 'cmd.uiZoomReset', keys: 'Ctrl+0', run: () => setUiScale(1) },
    { id: 'columns', label: 'cmd.columns', icon: 'columns', run: () => openColumnDialog(ui.tools, columnSettings, (cols) => { columnSettings = cols; list.setColumns(cols); void persist({ packetColumns: cols }); }), keywords: 'sütun column alan field' },
    { id: 'coloring', label: 'cmd.coloring', icon: 'palette', run: () => openColoringDialog(ui.tools, state.settings?.coloringRules ?? DEFAULT_RULES, state.settings?.colorRows !== false, (r, on) => { void persist({ coloringRules: r, colorRows: on }); rules = compileRules(r); list.refresh(); }), keywords: 'renk color kural rules' },
    { id: 'colorRows', label: 'cmd.colorRows', icon: 'palette', run: () => { const on = state.settings?.colorRows === false; void persist({ colorRows: on }); list.refresh(); showMessage(t(on ? 'view.colorsOn' : 'view.colorsOff')); }, checked: () => state.settings?.colorRows !== false },
    { id: 'exportPng', label: 'charts.exportPng', icon: 'export', run: () => void exportVisual('png'), enabled: () => currentVisual() !== null },
    { id: 'exportSvg', label: 'charts.exportSvg', icon: 'export', run: () => void exportVisual('svg'), enabled: () => currentVisual() !== null },
    { id: 'exportGif', label: 'charts.exportGif', icon: 'export', run: () => void exportArrowGif(), enabled: () => state.tab === 'arrows' && state.selectedConnection !== null && arrows.times().length > 1 },
    { id: 'performance', label: 'perf.toggle', icon: 'timeline', keywords: 'performans performance yavaş slow animasyon', run: () => void setPerformanceMode(perfReduced ? 'off' : 'on'), checked: () => perfReduced },
    { id: 'journey', label: 'cmd.journey', icon: 'arrows', run: () => { if (state.packet) openJourneyDialog(ui.tools, state.packet); }, enabled: () => state.packet !== null, keywords: 'yolculuk animasyon journey animation encapsulation katman' },
    { id: 'followStream', label: 'cmd.followStream', keys: 'Ctrl+Alt+Shift+S', icon: 'arrows', run: () => void followStream(), enabled: () => followTarget() !== null, keywords: 'stream akış takip follow tcp' },
    ...SECTIONS.filter((s) => s !== 'stats').map((section): Command => ({
      id: `analysis.${section}`, label: `an.sections.${section}`, icon: 'chart', run: () => openAnalysis(section), keywords: `analiz analysis ${section}`,
    })),
    ...STATS_KINDS.map((kind): Command => ({
      id: `stats.${kind}`, label: `an.stats.kind.${kind}`, icon: 'chart', run: () => openAnalysis('stats', kind), keywords: `istatistik statistics ${kind}`,
    })),
    { id: 'expert', label: 'menu.expert', icon: 'info', run: () => openAnalysis('expert'), keywords: 'uzman expert info sorun problem' },
    { id: 'demos', label: 'cmd.demos', icon: 'file', run: () => void showDemos(), keywords: 'demo örnek sample' },
    { id: 'tour', label: 'cmd.tour', icon: 'info', run: () => startTour(), keywords: 'tur gezi rehber guided tour intro' },
    { id: 'whatsNew', label: 'cmd.whatsNew', icon: 'info', run: () => state.update && renderUpdateDialog(ui.updateDialog, state.update), enabled: () => state.update !== null },
  );
}
registerCommands();

async function chooseFile(): Promise<void> {
  if (state.app?.isDesktop) {
    try {
      const picked = await api.pickFile();
      if (picked?.path) await openPathFile(picked.path);
    } catch (error) { showError(error); }
  } else ui.file.click();
}

/** Reads a key log file the user picks and sends it to the local server, which keeps it in memory only. */
async function loadTlsKeys(): Promise<void> {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = '.log,.txt,.keys,*/*';
  input.onchange = async () => {
    const file = input.files?.[0];
    if (!file) return;
    try {
      const result = await api.loadTlsKeys(await file.text());
      showMessage(t('tls.loaded', { count: formatNumber(result.secrets) }));
    } catch (error) {
      showError(error);
    }
  };
  input.click();
}

async function showDemos(): Promise<void> {
  const ids = await api.demos().catch(() => [] as string[]);
  openDemoDialog(ui.tools, ids, (id) => void openDemoFile(id), () => startTour());
}

async function openDemoFile(id: string): Promise<void> {
  resetForNewSession();
  state.upload = { name: id, abort: () => undefined, fraction: 0 };
  renderUpload();
  renderControls();
  try {
    const status = await api.openDemo(id);
    state.session = status;
    setAppMode('live');
    showMessage(t('file.done', { name: t(`demo.items.${id}.name`), count: formatNumber(status.packets) }));
    store.upsertConnections(await api.connections());
  } catch (error) {
    showError(error);
  } finally {
    state.upload = null;
    renderUpload();
    renderControls();
    renderStatus();
  }
}

async function openPathFile(path: string, fromTab = false): Promise<void> {
  const name = path.split(/[\\/]/).pop() ?? path;
  if (!fromTab) fileTabs.add({ name, path });
  renderFileTabs();
  resetForNewSession();
  state.upload = { name, abort: () => undefined, fraction: 0 };
  renderUpload();
  renderControls();
  try {
    const status = await api.openPath(path);
    state.session = status;
    showMessage(t('file.done', { name, count: formatNumber(status.packets) }));
    store.upsertConnections(await api.connections());
    await loadBookmarks();
    if (status.truncated) showMessage(t('file.truncated'), 'error');
  } catch (error) {
    showError(error);
  } finally {
    state.upload = null;
    renderUpload();
    renderControls();
    renderStatus();
    void refreshRecent();
  }
}

async function refreshRecent(): Promise<void> {
  try {
    const settings = await api.settings();
    if (state.settings) state.settings = { ...state.settings, recentFiles: settings.recentFiles };
    renderStart();
  } catch { /* the list is a convenience */ }
}

// ----- visual export (G5) -----
interface Visual { svg: () => SVGSVGElement | null; name: string }

/** The picture of the tab in front of the user: an arrow diagram, a chart, the map or the graph. */
function currentVisual(): Visual | null {
  const c = state.selectedConnection ? store.connections.get(state.selectedConnection) : undefined;
  switch (state.tab) {
    case 'arrows': return c ? { svg: () => arrows.exportSvg(), name: `arrows-${displayName(c)}` } : null;
    case 'charts': return charts.svg() ? { svg: () => charts.svg(), name: charts.exportName() } : null;
    case 'map': return worldMap.svg() ? { svg: () => worldMap.svg(), name: worldMap.exportName() } : null;
    case 'graph': return networkGraph.svg() ? { svg: () => networkGraph.svg(), name: networkGraph.exportName() } : null;
    default: return null;
  }
}

async function exportVisual(kind: 'png' | 'svg'): Promise<void> {
  const visual = currentVisual();
  const svg = visual?.svg();
  if (!visual || !svg) { showMessage(t('charts.exportNothing'), 'error'); return; }
  const name = safeFileName(visual.name, kind);
  try {
    if (kind === 'png') await savePng(svg, name, theme().bg);
    else saveSvg(svg, name, theme().bg);
    showMessage(t('charts.exportDone', { name }));
  } catch { showMessage(t('errors.generic'), 'error'); }
}

let gifJob: { cancelled: boolean } | null = null;

/** G5: the arrow diagram as an animated GIF: one frame per step through the connection's packets. */
async function exportArrowGif(): Promise<void> {
  const c = state.selectedConnection ? store.connections.get(state.selectedConnection) : undefined;
  if (!c || gifJob) return;
  const times = arrows.times();
  if (times.length < 2) { showMessage(t('charts.exportNothing'), 'error'); return; }
  const step = Math.max(1, Math.ceil(times.length / 40));
  const positions = times.filter((_, i) => i % step === 0 || i === times.length - 1);
  const job = { cancelled: false };
  gifJob = job;
  const saved = { position: playback.position, following: playback.following };
  try {
    const blob = await makeGif({
      positions, background: theme().bg, width: 900,
      frame: async (position) => {
        arrows.setPlayhead(position, false);
        await new Promise<void>((resolve) => requestAnimationFrame(() => requestAnimationFrame(() => resolve())));
        return arrows.exportSvg();
      },
      progress: (fraction) => {
        showMessage(t('charts.gifBusy', { percent: Math.round(fraction * 100) }));
        return !job.cancelled;
      },
    });
    if (blob) {
      const name = safeFileName(`arrows-${displayName(c)}`, 'gif');
      saveBlob(blob, name);
      showMessage(t('charts.exportDone', { name }));
    }
  } catch {
    showMessage(t('errors.generic'), 'error');
  } finally {
    gifJob = null;
    arrows.setPlayhead(saved.position, saved.following);
  }
}

// ----- performance mode (H6) -----
const frameMonitor = new FrameMonitor(() => {
  if ((state.settings?.performanceMode ?? 'auto') !== 'auto' || perfReduced) return;
  perfAuto = true;
  applyPerformance();
  showMessage(t('perf.autoOn'));
});

function applyPerformance(): void {
  const mode = state.settings?.performanceMode ?? 'auto';
  perfReduced = isReduced(mode, perfAuto, window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  const p = perfSettings(perfReduced);
  document.documentElement.classList.toggle('perf-reduced', !p.animations);
  worldMap.setFancy(p.fancyMap);
  networkGraph.setReduced(perfReduced);
  restartChartTimer(p.chartIntervalMs);
}

async function setPerformanceMode(mode: 'auto' | 'on' | 'off'): Promise<void> {
  perfAuto = false;
  await persist({ performanceMode: mode });
  applyPerformance();
}

let chartTimer: number | undefined;
/** Live charts and the map poll the server; the reduced profile polls less often. */
function restartChartTimer(intervalMs: number): void {
  clearInterval(chartTimer);
  chartTimer = window.setInterval(() => {
    if (document.hidden) return;
    if (state.tab === 'charts') charts.refresh();
    else if (state.tab === 'map') void worldMap.refresh();
  }, intervalMs);
}

// ----- menus (P12) -----
const SEP = { separator: true } as const;
const menuBar = new MenuBar(ui.menubar, [
  {
    id: 'file', label: 'menu.file',
    entries: () => [cmd('captureWizard'), cmd('open'), cmd('folderSummary'), recentSubmenuEntries(), cmd('save'), cmd('report'), cmd('exportPng'), cmd('exportSvg'), cmd('exportGif'), SEP, cmd('settings')].flat(),
  },
  { id: 'edit', label: 'menu.edit', entries: () => [cmd('copyRow'), cmd('bookmark'), cmd('markPacket'), cmd('nextMark'), cmd('prevMark'), cmd('timeRef'), cmd('diff'), SEP, cmd('alerts'), cmd('profiles'), cmd('focusFilter'), cmd('clearFilter'), SEP, cmd('gotoPacket'), cmd('palette')] },
  {
    id: 'view', label: 'menu.view',
    entries: () => [...TABS.map((tab) => cmd(`tab.${tab}`)), SEP, cmd('toggleLeft'), cmd('toggleRight'), cmd('toggleTimeline'), cmd('resetLayout'), SEP, cmd('columns'), cmd('coloring'), cmd('colorRows'), SEP, cmd('theme'), cmd('performance'), cmd('uiZoomIn'), cmd('uiZoomOut'), cmd('uiZoomReset')],
  },
  { id: 'capture', label: 'menu.capture', entries: () => [cmd('start'), cmd('pause'), cmd('stop'), SEP, cmd('refresh')] },
  {
    id: 'analyze', label: 'menu.analyze',
    entries: () => [cmd('tab.arrows'), cmd('tab.onion'), cmd('journey'), cmd('followStream'), cmd('tlsKeys'), SEP, ...SECTIONS.filter((s) => s !== 'stats').map((s) => cmd(`analysis.${s}`)), SEP, cmd('expert')],
  },
  { id: 'stats', label: 'menu.stats', entries: () => STATS_KINDS.map((k) => cmd(`stats.${k}`)) },
  { id: 'help', label: 'menu.help', entries: () => [cmd('tour'), cmd('demos'), SEP, cmd('shortcuts'), cmd('palette'), SEP, cmd('whatsNew')] },
]);

function recentSubmenuEntries(): MenuEntry[] {
  const recent = (state.settings?.recentFiles ?? []).filter((f) => f.path).slice(0, 8);
  const entries: MenuEntry[] = [SEP];
  if (recent.length === 0) entries.push({ id: 'recent.none', label: 'menu.noRecent', run: () => undefined, enabled: () => false });
  for (const f of recent) entries.push({ id: `recent.${f.path}`, label: '', text: () => f.name, run: () => void openPathFile(f.path!), icon: 'file' });
  if (recent.length) entries.push({ id: 'recent.clear', label: 'menu.clearRecent', run: () => void clearRecent() });
  entries.push(SEP);
  return entries;
}

async function clearRecent(): Promise<void> {
  try {
    const next = await api.clearRecentFiles();
    if (state.settings) state.settings = { ...state.settings, recentFiles: next.recentFiles };
    renderStart();
  } catch (error) { showError(error); }
}

// ----- context menus (P13) -----
ui.workspace.querySelector('[data-connections]')!.addEventListener('contextmenu', (e) => {
  const item = (e.target as HTMLElement).closest<HTMLElement>('[data-key]');
  const c = item ? store.connections.get(item.dataset.key!) : undefined;
  if (!c) return;
  e.preventDefault();
  void selectConnection(c.key, false);
  const entries: MenuEntry[] = [];
  const add = (text: string) => {
    if (parseFilter(text).ok) entries.push({ id: `cf.${text}`, label: '', text: () => `${t('ctx.applyFilter')}: ${text}`, icon: 'filter', run: () => useFilter(text) });
  };
  add(`host:${c.server.address}`);
  if (c.app) add(`app:${c.app}`);
  add(`port:${c.server.port}`);
  const marked = bookmarks.has('connection', c.key);
  entries.push(SEP,
    { id: 'cb', label: 'cmd.bookmark', text: () => t(marked ? 'bookmarks.remove' : 'bookmarks.add').replace('★ ', ''), keys: 'B', icon: 'bookmark', run: () => void toggleBookmark() },
    { id: 'cs', label: 'cmd.followStream', icon: 'arrows', run: () => void followStream(c.key), enabled: () => c.transport === 'tcp' || c.transport === 'udp' },
    { id: 'cx', label: 'ctx.exportConnection', icon: 'export', run: () => openSave() },
    { id: 'cc', label: 'ctx.copy', text: () => `${t('ctx.copy')}: ${displayName(c)}`, icon: 'copy', run: () => void copyText(displayName(c)) });
  showMenu(entries, (e as MouseEvent).clientX, (e as MouseEvent).clientY, { label: displayName(c) });
});

ui.workspace.querySelector('[data-onion]')!.addEventListener('contextmenu', (e) => {
  const el = (e.target as HTMLElement).closest<HTMLElement>('[data-field]');
  if (!el || !state.packet) return;
  const ref = allFields(state.packet.layers).find((r) => fieldId(r) === el.dataset.field);
  if (!ref) return;
  e.preventDefault();
  const key = ref.field.key;
  showMenu([
    { id: 'fv', label: 'ctx.copyValue', icon: 'copy', run: () => void copyText(ref.field.value) },
    { id: 'fn', label: 'ctx.copyName', icon: 'copy', run: () => void copyText(key) },
    ...(/^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$/i.test(key) ? [{
      id: 'fc', label: 'ctx.addColumn', icon: 'columns',
      run: () => {
        if (columnSettings.some((c) => c.field === key)) return;
        columnSettings = [...columnSettings, { id: 'field', field: key }];
        list.setColumns(columnSettings);
        void persist({ packetColumns: columnSettings });
        showMessage(t('ctx.columnAdded', { field: key }));
      },
    }] : []),
  ], (e as MouseEvent).clientX, (e as MouseEvent).clientY, { label: key });
});

function packetMenu(row: PacketRow): MenuEntry[] {
  const filters: MenuEntry[] = [];
  const add = (label: string, text: string) => {
    if (parseFilter(text).ok) filters.push({ id: `f.${text}`, label: '', text: () => `${t('ctx.applyFilter')}: ${label}`, run: () => useFilter(text), icon: 'filter' });
  };
  add(`host:${row.src}`, `host:${row.src}`);
  if (row.dst !== row.src) add(`host:${row.dst}`, `host:${row.dst}`);
  if (row.srcPort) add(`port:${row.srcPort}`, `port:${row.srcPort}`);
  if (row.dstPort && row.dstPort !== row.srcPort) add(`port:${row.dstPort}`, `port:${row.dstPort}`);
  const proto = row.proto.toLowerCase();
  if (parseFilter(proto).ok) add(proto, proto);
  const bookmarked = bookmarks.has('packet', row.n);
  return [
    ...filters,
    ...(filters.length ? [SEP] : []),
    { id: 'c.diff', label: 'cmd.diff', keys: 'D', icon: 'copy', run: () => void compareWithBase() },
    { id: 'c.mark', label: 'cmd.markPacket', keys: 'M', icon: 'bookmark', run: () => markSelected() },
    { id: 'c.timeRef', label: 'cmd.timeRef', keys: 'T', icon: 'timeline', run: () => setTimeReference() },
    { id: 'c.bookmark', label: 'cmd.bookmark', text: () => t(bookmarked ? 'bookmarks.remove' : 'bookmarks.add').replace('★ ', ''), keys: 'B', icon: 'bookmark', run: () => void toggleBookmark() },
    { id: 'c.copyNo', label: 'cmd.copyNumber', icon: 'copy', run: () => void copyText(String(row.n)) },
    { id: 'c.copyRow', label: 'cmd.copyRow', icon: 'copy', run: () => void copyText(packetSummary(row)) },
    ...(row.conn ? [{ id: 'c.export', label: 'ctx.exportConnection', icon: 'export', run: () => { void selectConnection(row.conn!, false); openSave(); } }] : []),
    SEP,
    cmd('followStream'),
  ];
}

// ---------- modes (Stage 9: the laboratory replaces the workspace) ----------

function setAppMode(mode: typeof appMode): void {
  appMode = mode;
  const inLab = mode === 'lab';
  const inTools = mode === 'tools';
  const inLearn = mode === 'learn';
  ui.lab.hidden = !inLab;
  ui.toolsHost.hidden = !inTools;
  ui.learnHost.hidden = !inLearn;
  ui.workspace.hidden = inLab || inTools || inLearn;
  ui.timelineHost.hidden = inLab || inTools || inLearn;
  ui.modes.querySelectorAll<HTMLButtonElement>('[data-mode]').forEach((b) => b.classList.toggle('active', b.dataset.mode === mode || (mode === 'file' && b.dataset.mode === 'live')));
  if (inLab) void lab.show();
  if (inTools) void toolsView.show();
  if (inLearn) void learnView.show(); else learnView.hide();
}

document.addEventListener('click', (e) => {
  const term = (e.target as HTMLElement).closest<HTMLElement>('abbr.term[data-term]');
  if (term && !term.closest('[data-learn]')) { setAppMode('learn'); learnView.showTerm(term.dataset.term!); }
});

ui.modes.addEventListener('click', (e) => {
  const button = (e.target as HTMLElement).closest<HTMLButtonElement>('button[data-mode]');
  if (button?.dataset.mode === 'demo') { void showDemos(); return; }
  // "File" used to be a mode that looked exactly like Live; it now opens the file chooser.
  if (button?.dataset.mode === 'file') { void chooseFile(); return; }
  if (button && !button.disabled) setAppMode(button.dataset.mode as typeof appMode);
});

// ---------- rendering ----------

function renderStatic(): void {
  ui.modes.innerHTML = MODES.map((m) => {
    const enabled = true;
    return `<button type="button" data-mode="${m}" class="mode ${m === appMode || (m === 'live' && appMode === 'file') ? 'active' : ''}" ${enabled ? '' : 'disabled'}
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
  ui.presets.innerHTML = presetOptions();
  ui.themeToggle.title = t('theme.toggle');
  ui.help.title = t('shortcuts.title');
  renderTabs();
  menuBar.render();
  ui.menubar.setAttribute('aria-label', t('a11y.menubar'));
  ui.modes.setAttribute('aria-label', t('a11y.modes'));
  ui.skip.textContent = t('a11y.skip');
  ui.splitLeft.setAttribute('aria-label', t('a11y.splitLeft'));
  ui.splitRight.setAttribute('aria-label', t('a11y.splitRight'));
  ui.refresh.setAttribute('aria-label', t('capture.refresh'));
  ui.themeToggle.setAttribute('aria-label', t('theme.toggle'));
  ui.help.setAttribute('aria-label', t('shortcuts.title'));
  ui.settings.setAttribute('aria-label', t('settings.title'));
  ui.settings.title = t('settings.title');
  for (const [tab, stage] of Object.entries(LATER)) {
    $(`[data-page="${tab}"]`).innerHTML = `<div class="empty">${escapeHtml(t('tabs.later', { stage: stage! }))}</div>`;
  }
  connections.retranslate();
  analyses.retranslate();
  lab.retranslate();
  toolsView.retranslate();
  learnView.retranslate();
  arrows.retranslate();
  onion.retranslate();
  timeline.retranslate();
  charts.refresh();
  void worldMap.refresh();
  networkGraph.refresh();
  renderExplainPanel(ui.explain, state.explain);
  ui.drop.textContent = t('file.drop');
  renderInterfaces();
  renderControls();
  renderStatus();
  renderNpcapBanner(ui.npcap, state.npcap, state.app?.isDesktop ?? false);
  renderMessage();
  renderUpload();
  list.retranslate();
  renderStart();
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
  renderStart();
}

let nowStrip: { text: string; problem: string | null } | null = null;
let nowBaseline = new Map<string, number>();
let nowSeq = 0;

/** "What is happening now" (live capture): busiest application in the last seconds and the latest problem. */
function updateNowStrip(): void {
  const s = state.session;
  const active = s?.sourceKind === 'live' && s.state === 'running';
  if (!active) {
    if (nowStrip) { nowStrip = null; nowBaseline = new Map(); renderStatus(); }
    return;
  }
  const events = [...store.events.values()].flat();
  const r = liveNow(store.connections.values(), nowBaseline, 3, events, nowSeq);
  nowBaseline = byteSnapshot(store.connections.values());
  nowSeq = events.reduce((m, e) => Math.max(m, e.seq), nowSeq);
  const text = r.talker ? t('status.now', { name: r.talker.name, rate: `${formatBytes(r.bytesPerSecond)}/s` }) : t('status.nowIdle');
  nowStrip = { text, problem: r.problem?.summary ?? nowStrip?.problem ?? null };
  renderStatus();
}

function renderStatus(): void {
  const s = state.session;
  const stateName = s?.state ?? 'idle';
  const parts = [
    `<span class="state state-${stateName}">${escapeHtml(t(`status.state.${stateName}`))}${s?.sourceName ? ` · ${escapeHtml(s.sourceName)}` : ''}</span>`,
    `<span>${escapeHtml(t('status.packets', { count: formatNumber(s?.packets ?? 0) }))} (${formatBytes(s?.bytes ?? 0)})</span>`,
    `<span>${escapeHtml(t('status.rate', { rate: formatNumber(s?.packetsPerSecond ?? 0) }))}</span>`,
    ...(nowStrip ? [`<span class="live-now" aria-live="off">${escapeHtml(nowStrip.text)}</span>`, ...(nowStrip.problem ? [`<span class="warn" title="${escapeHtml(nowStrip.problem)}">${escapeHtml(t('status.nowProblem', { summary: nowStrip.problem.length > 60 ? `${nowStrip.problem.slice(0, 57)}...` : nowStrip.problem }))}</span>`] : [])] : []),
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
  ui.message.setAttribute('role', state.message?.kind === 'error' ? 'alert' : 'status');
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
  const wantsContrast = settings.theme === 'contrast' || (settings.theme === 'system' && window.matchMedia('(prefers-contrast: more)').matches);
  const dark = settings.theme === 'system' ? window.matchMedia('(prefers-color-scheme: dark)').matches : settings.theme === 'dark';
  document.documentElement.dataset.theme = wantsContrast ? 'contrast' : dark ? 'dark' : 'light';
  document.documentElement.dataset.palette = settings.palette === 'colorBlind' ? 'colorblind' : 'standard';
  setPalette(settings.palette === 'colorBlind' ? 'colorBlind' : 'standard');
  timeline.redraw();
  charts.refresh();
  void worldMap.refresh();
  networkGraph.refresh();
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

let wizardTimer: number | undefined;

async function startWizardCapture(interfaceId: string, plan: { filter: string | null; minutes: number }): Promise<void> {
  state.selectedInterface = interfaceId;
  ui.iface.value = interfaceId;
  captureFilter.set(plan.filter);
  await startLive();
  window.clearTimeout(wizardTimer);
  if (plan.minutes > 0 && state.session?.state === 'running') {
    wizardTimer = window.setTimeout(() => { if (state.session?.state === 'running') { ui.stop.click(); showMessage(t('wizard.stopped', { n: plan.minutes })); } }, plan.minutes * 60_000);
  }
}

async function startLive(): Promise<void> {
  if (!state.selectedInterface) return;
  if (!(await captureFilter.ensureValid())) {
    showMessage(t('captureFilter.invalid', { detail: '' }), 'error');
    return;
  }
  resetForNewSession();
  fileTabs.clearActive();
  renderFileTabs();
  try {
    state.session = await api.startLive(state.selectedInterface, captureFilter.value);
    state.sessionId = state.session.id;
  } catch (error) {
    showError(error);
  }
  renderControls();
  renderStatus();
}

async function openFile(file: File, fromTab = false): Promise<void> {
  if (!fromTab) fileTabs.add({ name: file.name, file });
  renderFileTabs();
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

// ---------- file tabs (item 21) ----------

const fileTabs = new FileTabs();

function renderFileTabs(): void {
  const all = fileTabs.all;
  ui.fileTabs.hidden = all.length === 0;
  ui.fileTabs.innerHTML = all.map((tab) => `<span class="file-tab ${tab.id === fileTabs.activeId ? 'active' : ''}" role="tab" aria-selected="${tab.id === fileTabs.activeId}">
    <button type="button" class="ghost" data-file-tab="${tab.id}" title="${escapeHtml(tab.path ?? tab.name)}">${escapeHtml(tab.name)}</button>
    <button type="button" class="ghost icon" data-file-tab-close="${tab.id}" aria-label="${escapeHtml(t('fileTabs.close', { name: tab.name }))}">✕</button></span>`).join('');
}

function openFileTab(tab: { file?: File; path?: string }): void {
  if (state.upload) return;
  if (tab.file) void openFile(tab.file, true);
  else if (tab.path) void openPathFile(tab.path, true);
}

ui.fileTabs.addEventListener('click', (e) => {
  const b = (e.target as HTMLElement).closest<HTMLElement>('button');
  if (!b) return;
  if (b.dataset.fileTab) {
    const tab = fileTabs.get(Number(b.dataset.fileTab));
    if (tab && tab.id !== fileTabs.activeId) { fileTabs.activeId = tab.id; renderFileTabs(); openFileTab(tab); }
  } else if (b.dataset.fileTabClose) {
    const closing = Number(b.dataset.fileTabClose);
    const wasActive = fileTabs.activeId === closing;
    const next = fileTabs.close(closing);
    renderFileTabs();
    if (wasActive && next) openFileTab(next);
  }
});

// ---------- selection, tabs, filter ----------

function renderTabs(): void {
  ui.tabs.innerHTML = TABS.map(
    (tab, i) => `<button type="button" role="tab" class="tab ${tab === state.tab ? 'active' : ''}" data-tab="${tab}" aria-selected="${tab === state.tab}" tabindex="${tab === state.tab ? 0 : -1}"
      title="Ctrl+${i + 1}">${escapeHtml(t(`tabs.${tab}`))}</button>`,
  ).join('');
}

function showTab(tab: Tab): void {
  state.tab = tab;
  renderTabs();
  document.querySelectorAll<HTMLElement>('[data-page]').forEach((page) => { page.hidden = page.dataset.page !== tab; });
  renderStart();
  charts.setVisible(tab === 'charts');
  worldMap.setVisible(tab === 'map');
  networkGraph.setVisible(tab === 'graph');
  analyses.setVisible(tab === 'analyses');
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
  charts.refresh();
  // Live batches can be sampled under load (H1): fetch the complete event list once.
  try {
    const events = await api.events(key);
    if (state.selectedConnection !== key) return;
    store.setConnectionEvents(key, events);
    charts.refresh();
  } catch (error) {
    showError(error);
  }
}

/** The application a plain `app:name` filter follows, matched to a known application name. */
function followedApp(text: string): string | null {
  const m = /^\s*app:(\S+)\s*$/i.exec(text);
  if (!m) return null;
  const want = m[1].toLowerCase();
  const names = new Set<string>();
  for (const c of store.connections.values()) if (c.app) names.add(c.app);
  return [...names].find((n) => n.toLowerCase().replace(/\.exe$/, '') === want) ?? null;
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
  connections.setFollowed(followedApp(text));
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
    exportTable: async (format, scope) => {
      const source = scope === 'filtered' && filtered ? filtered : scope === 'connection' ? list.allRows().filter((r) => r.conn === state.selectedConnection) : list.allRows();
      const table = packetRowsToTable(source);
      if (format === 'csv') saveBlob(new Blob([toCsv(table)], { type: 'text/csv;charset=utf-8' }), 'packets.csv');
      else saveBlob(new Blob([toJson(table)], { type: 'application/json' }), 'packets.json');
    },
    saveSession: () => run(() => download('/api/session/save', {}, 'capture.pwsession')),
    previewAnonymized: (choices, scope) => api.anonymizePreview(anonymizeBody(choices, scope, filtered)),
    exportAnonymized: async (choices, scope) => {
      await run(() => download('/api/export/anonymized', anonymizeBody(choices, scope, filtered), 'capture-anonymous.pcapng'));
    },
  });
}

function anonymizeBody(choices: { removePayload: boolean; scrubDnsNames: boolean; normalizeTime: boolean }, scope: ExportScope, filtered: readonly { n: number }[] | null) {
  return {
    ...choices,
    ranges: scope === 'filtered' && filtered ? toRanges(filtered.map((r) => r.n)) : null,
    connection: scope === 'connection' ? state.selectedConnection : null,
  };
}

const alerts = new AlertEngine([]);
const alertHistory: (AlertHit & { at: number })[] = [];

/** Live capture only: a packet matching an alert rule raises a notice and gets a mark. */
function checkAlerts(rows: readonly PacketRow[]): void {
  if (state.session?.sourceKind !== 'live') return;
  for (const hit of alerts.check(rows, rowContext)) {
    alertHistory.push({ ...hit, at: Date.now() });
    if (alertHistory.length > 200) alertHistory.shift();
    showMessage(t('alerts.fired', { rule: hit.rule, n: hit.packet, count: hit.count }));
    if (!list.isFlagged(hit.packet)) list.toggleFlag(hit.packet);
  }
}

let diffBase: number | null = null;

/** First call remembers the selected packet; the next call (on another packet) compares the two. */
async function compareWithBase(): Promise<void> {
  const n = state.selectedPacket;
  if (n === null) return;
  if (diffBase === null || diffBase === n) {
    diffBase = n;
    showMessage(t('diff.baseSet', { n }));
    return;
  }

  try {
    const [a, b] = await Promise.all([api.packet(diffBase), api.packet(n)]);
    openDiffDialog(ui.dialog, a, b);
    diffBase = null;
  } catch (error) {
    showError(error);
  }
}

function applyTemplate(id: Parameters<typeof templatePatch>[0]): void {
  const patch = templatePatch(id);
  if (!patch) return;
  void persist(patch).then(() => {
    if (state.settings) applySettingsToUi(state.settings);
    if (!ui.start.disabled || state.session?.state !== 'running') captureFilter.set(patch.captureFilter);
    showMessage(t('profiles.applied', { name: t(`profiles.items.${id}.name`) }));
  });
}

function markSelected(): void {
  if (state.selectedPacket === null) return;
  const on = list.toggleFlag(state.selectedPacket);
  showMessage(t(on ? 'view.markOn' : 'view.markOff', { n: state.selectedPacket }));
}

function gotoMark(dir: 1 | -1): void {
  const n = list.nextFlagged(state.selectedPacket, dir);
  if (n === null) { showMessage(t('view.noMarks')); return; }
  void selectPacket(n, 'timeline');
}

function setTimeReference(): void {
  const set = list.setTimeRef(list.hasTimeRef() && state.selectedPacket === null ? null : state.selectedPacket);
  showMessage(t(set ? 'view.timeRefOn' : 'view.timeRefOff'));
}

async function makeReport(): Promise<void> {
  try {
    showMessage(t('report.preparing'));
    await printReport(state.session?.sourceName ?? t('report.untitled'), analyses.comparisonSlots);
  } catch (error) {
    showError(error);
  }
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
  window.clearTimeout(wizardTimer);
  try { state.session = await api.stop(); } catch (error) { showError(error); }
  renderControls();
  renderStatus();
});
ui.open.addEventListener('click', () => void chooseFile());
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
ui.tabs.addEventListener('keydown', (e) => {
  if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
  const next = TABS[(TABS.indexOf(state.tab) + (e.key === 'ArrowRight' ? 1 : -1) + TABS.length) % TABS.length];
  showTab(next);
  ui.tabs.querySelector<HTMLElement>(`[data-tab="${next}"]`)?.focus();
  e.preventDefault();
});
let filterTimer: number | undefined;
ui.filter.addEventListener('input', () => {
  clearTimeout(filterTimer);
  filterTimer = window.setTimeout(() => applyFilter(ui.filter.value), 150);
});
function savedFilterList(): SavedFilter[] { return [...(state.settings?.savedFilters ?? [])]; }
function setSavedFilters(next: SavedFilter[]): void { void persist({ savedFilters: next }); ui.presets.innerHTML = presetOptions(); }
function savedDisplayOptions(): string {
  return savedFilterList().filter((f) => f.kind === 'display').map((f) => `<option value="${escapeHtml(f.expression)}">${escapeHtml(f.name)} — ${escapeHtml(f.expression)}</option>`).join('')
    + `<option value="__save__">${escapeHtml(t('savedFilters.saveCurrent'))}</option><option value="__manage__">${escapeHtml(t('savedFilters.manage'))}</option>`;
}
function presetOptions(): string {
  return `<option value="">${escapeHtml(t('filter.presets.title'))}</option>` + PRESET_FILTERS.map(
    (p) => `<option value="${escapeHtml(p.filter)}">${escapeHtml(t(`filter.presets.${p.id}`))} — ${escapeHtml(p.filter)}</option>`,
  ).join('') + savedDisplayOptions();
}
ui.presets.addEventListener('change', () => {
  const choice = ui.presets.value;
  if (choice === '__save__' || choice === '__manage__') {
    ui.presets.value = '';
    if (choice === '__manage__') { openSavedFilters(ui.smallDialog, savedFilterList(), 'display', setSavedFilters, (x) => { ui.filter.value = x; applyFilter(x); }); return; }
    const text = ui.filter.value.trim();
    if (!text) { showMessage(t('savedFilters.empty'), 'error'); return; }
    void askFilterName(ui.smallDialog, text).then((name) => { if (name) setSavedFilters(withSavedFilter(savedFilterList(), { name, expression: text, kind: 'display' })); });
    return;
  }
  ui.filter.value = ui.presets.value;
  ui.presets.value = '';
  applyFilter(ui.filter.value);
});
ui.themeToggle.addEventListener('click', () => void toggleTheme());
ui.help.addEventListener('click', () => openShortcutsDialog(ui.helpDialog, saveShortcuts));

let graphTimer: number | undefined;
store.onChange((what) => {
  if (what === 'connections' || what === 'reset') renderConnections();
  if (state.tab === 'charts' && (what === 'events' || what === 'reset')) charts.refresh();
  if (state.tab === 'analyses' && what === 'reset') analyses.refresh();
  if (state.tab === 'graph' && (what === 'connections' || what === 'reset') && graphTimer === undefined) {
    graphTimer = window.setTimeout(() => { graphTimer = undefined; networkGraph.refresh(); }, 2500);
  }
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
const frame = (now: number) => {
  frameMonitor.frame(now);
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
    case 'openFile': void chooseFile(); break;
    case 'palette': openPalette(''); break;
    case 'toggleLeft': commands.run('toggleLeft'); break;
    case 'toggleRight': commands.run('toggleRight'); break;
    case 'uiZoomIn': commands.run('uiZoomIn'); break;
    case 'uiZoomOut': commands.run('uiZoomOut'); break;
    case 'uiZoomReset': commands.run('uiZoomReset'); break;
    case 'menu': menuBar.focus(); break;
    case 'save': openSave(); break;
    case 'bookmark': void toggleBookmark(); break;
    case 'markPacket': markSelected(); break;
    case 'diff': void compareWithBase(); break;
    case 'nextMark': gotoMark(1); break;
    case 'prevMark': gotoMark(-1); break;
    case 'timeRef': setTimeReference(); break;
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
    case 'help': openShortcutsDialog(ui.helpDialog, saveShortcuts); break;
    default: {
      const index = Number(action.slice(3)) - 1;
      if (TABS[index]) showTab(TABS[index]);
    }
  }
});

/** G3: dark → light → follow the system → dark. Saved like every other setting. */
async function toggleTheme(): Promise<void> {
  if (!state.settings) return;
  const order = ['dark', 'light', 'contrast', 'system'] as const;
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
  applySettingsToUi(next);
  applyPerformance();
  charts.refresh();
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
  void loadGlossary();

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

  // P16: a capture file given on the command line (or "Open with…") opens straight away.
  try {
    const startup = await api.startupFile();
    if (startup?.path) void openPathFile(startup.path);
  } catch { /* none */ }

  // I1: the tour opens once on the very first start.
  if (!tourSeen()) setTimeout(() => startTour(), 800);

  void connectLive({
    onPackets: (batch) => {
      switchSession(batch.sessionId);
      list.append(batch.rows);
      checkAlerts(batch.rows);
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
  setInterval(updateNowStrip, 3000);
  // Applications with open sockets feed the "follow application" selector (Windows only).
  setInterval(() => {
    if (document.hidden || state.session?.sourceKind !== 'live') return;
    api.apps().then((apps) => connections.setApps(apps)).catch(() => undefined);
  }, 5000);
}

void boot();
