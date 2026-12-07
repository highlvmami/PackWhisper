// PackWhisper web UI — stage 1: interface picker, live capture, file open, packet list.
import './styles/app.css';
import { api, ApiError, uploadCaptureFile } from './api';
import { connectLive } from './live';
import { onLanguageChange, setLanguage, t } from './i18n';
import { escapeHtml, formatBytes, formatNumber } from './format';
import { PacketList } from './views/packetList';
import { renderPacketDetail } from './views/packetDetail';
import { renderNpcapBanner } from './views/npcapBanner';
import { openSettingsDialog } from './views/settingsDialog';
import { renderUpdateDialog } from './views/updateDialog';
import type { AppInfo, AppSettings, CaptureInterface, NpcapStatus, SessionStatus, UpdateStatus } from './types';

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
}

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
};

const MODES = ['live', 'file', 'lab', 'tools', 'learn', 'demo'] as const;

document.querySelector<HTMLDivElement>('#app')!.innerHTML = `
  <header class="topbar">
    <div class="brand"><img alt="" src="/branding/logo.svg" width="28" height="28" /><span data-app-name>PackWhisper</span></div>
    <nav class="modes" data-modes></nav>
    <div class="capture-controls">
      <select data-interface aria-label="interface"></select>
      <button type="button" class="ghost icon" data-refresh>⟳</button>
      <button type="button" data-start></button>
      <button type="button" data-pause class="ghost"></button>
      <button type="button" data-stop class="ghost"></button>
      <span class="divider"></span>
      <button type="button" data-open class="ghost"></button>
      <input type="file" data-file accept=".pcap,.pcapng,.cap" hidden />
    </div>
    <input class="filter" data-filter disabled />
    <button type="button" class="ghost icon" data-settings aria-label="settings">⚙</button>
  </header>
  <section class="banner" data-npcap hidden></section>
  <div class="message" data-message hidden></div>
  <main class="workspace">
    <section class="list-host" data-list></section>
    <section class="detail" data-detail hidden></section>
  </main>
  <div class="drop-overlay" data-drop hidden></div>
  <div class="upload" data-upload hidden></div>
  <footer class="statusbar" data-status></footer>
  <dialog data-dialog></dialog>
  <dialog data-update-dialog class="update-dialog"></dialog>`;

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
  file: $<HTMLInputElement>('[data-file]'),
  filter: $<HTMLInputElement>('[data-filter]'),
  settings: $<HTMLButtonElement>('[data-settings]'),
  npcap: $('[data-npcap]'),
  message: $('[data-message]'),
  detail: $('[data-detail]'),
  drop: $('[data-drop]'),
  upload: $('[data-upload]'),
  status: $('[data-status]'),
  dialog: $<HTMLDialogElement>('[data-dialog]'),
  updateDialog: $<HTMLDialogElement>('[data-update-dialog]'),
};

const list = new PacketList($('[data-list]'), 5000, (n) => void showDetail(n));

// ---------- rendering ----------

function renderStatic(): void {
  ui.modes.innerHTML = MODES.map((m) => {
    const enabled = m === 'live' || m === 'file';
    return `<button type="button" class="mode ${m === 'live' ? 'active' : ''}" ${enabled ? '' : 'disabled'}
      title="${escapeHtml(enabled ? t(`modes.${m}`) : t('modes.comingSoon'))}">${escapeHtml(t(`modes.${m}`))}</button>`;
  }).join('');
  ui.open.textContent = t('file.open');
  ui.refresh.title = t('capture.refresh');
  ui.filter.placeholder = 'dns · port:443 · host:example.com';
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
  if (state.sessionId !== null) resetForNewSession();
  state.sessionId = id;
}

function resetForNewSession(): void {
  list.clear();
  ui.detail.hidden = true;
}

async function startLive(): Promise<void> {
  if (!state.selectedInterface) return;
  resetForNewSession();
  try {
    state.session = await api.startLive(state.selectedInterface);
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

async function showDetail(n: number): Promise<void> {
  try {
    const packet = await api.packet(n);
    renderPacketDetail(ui.detail, packet, () => { ui.detail.hidden = true; });
  } catch (error) {
    showError(error);
  }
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
ui.file.addEventListener('change', () => {
  const file = ui.file.files?.[0];
  ui.file.value = '';
  if (file) void openFile(file);
});
ui.settings.addEventListener('click', () => {
  if (state.settings) void openSettingsDialog(ui.dialog, state.settings, onSettingsChanged, onUpdateStatus);
});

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
      list.append(await api.packets(Math.max(1, current.packets - limit + 1), limit));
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
    },
    onStatus: (status) => {
      switchSession(status.id);
      state.session = status;
      list.total = status.packets;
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
