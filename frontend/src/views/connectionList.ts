// Left panel: connections (uygulama simgesi, alan adı veya IP:port, durum rozeti, protokol
// rozeti, veri miktarı) with optional grouping. Application name and icon come from A5
// (live capture on Windows); files have no process information.
import { t } from '../i18n';
import { escapeHtml, formatBytes } from '../format';
import type { AppSocketsInfo, ConnectionInfo } from '../types';

export type GroupBy = 'none' | 'app' | 'domain';
const MAX_RENDERED = 600;

export class ConnectionList {
  private items: ConnectionInfo[] = [];
  private selected: string | null = null;
  private groupBy: GroupBy = 'none';
  private marked = new Set<string>();
  private queued = false;
  private readonly body: HTMLElement;
  private readonly head: HTMLElement;
  private apps: AppSocketsInfo[] = [];
  private followed: string | null = null;
  /** Called when the user picks an application to follow (null = all applications). */
  onFollow: ((name: string | null) => void) | null = null;

  constructor(host: HTMLElement, private readonly onSelect: (key: string) => void) {
    host.classList.add('connection-list');
    host.innerHTML = `<div class="cl-head"></div><div class="cl-body" tabindex="0"></div>`;
    this.head = host.querySelector('.cl-head')!;
    this.body = host.querySelector('.cl-body')!;
    this.body.addEventListener('click', (e) => {
      const item = (e.target as HTMLElement).closest<HTMLElement>('[data-key]');
      if (item) this.select(item.dataset.key!);
    });
    this.body.addEventListener('keydown', (e) => {
      if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
      e.preventDefault();
      const keys = [...this.body.querySelectorAll<HTMLElement>('[data-key]')].map((el) => el.dataset.key!);
      const i = keys.indexOf(this.selected ?? '');
      const next = keys[Math.min(keys.length - 1, Math.max(0, i + (e.key === 'ArrowDown' ? 1 : -1)))];
      if (next) this.select(next);
    });
    this.renderHead();
  }

  get selectedKey(): string | null {
    return this.selected;
  }

  set(items: ConnectionInfo[]): void {
    this.items = items;
    this.queue();
  }

  select(key: string | null, notify = true): void {
    this.selected = key;
    this.queue();
    if (key && notify) this.onSelect(key);
  }

  /** Bookmarked connections (G4) get a star. */
  setMarked(keys: Set<string>): void {
    this.marked = keys;
    this.queue();
  }

  /** Applications with open sockets (live capture on Windows); feeds the follow selector. */
  setApps(apps: AppSocketsInfo[]): void {
    const names = (list: AppSocketsInfo[]) => list.map((a) => `${a.name}|${a.ancestors ?? ''}`).join(';');
    if (names(apps) === names(this.apps)) return;
    this.apps = apps;
    this.renderHead();
  }

  /** The followed application, set from outside when the display filter changes. */
  setFollowed(name: string | null): void {
    if (name === this.followed) return;
    this.followed = name;
    this.renderHead();
  }

  retranslate(): void {
    this.renderHead();
    this.queue();
  }

  private renderHead(): void {
    const names = [...new Set(this.apps.map((a) => a.name))].sort((a, b) => a.localeCompare(b));
    if (this.followed && !names.includes(this.followed)) names.unshift(this.followed);
    const chain = this.apps.find((a) => a.name === this.followed)?.ancestors;
    const follow = names.length > 0 || this.followed
      ? `<label class="muted">${escapeHtml(t('connections.follow'))}
          <select data-follow>
            <option value="">${escapeHtml(t('connections.followNone'))}</option>
            ${names.map((n) => `<option value="${escapeHtml(n)}" ${n === this.followed ? 'selected' : ''}>${escapeHtml(n)}</option>`).join('')}
          </select>
        </label>
        ${chain ? `<div class="muted cl-tree" title="${escapeHtml(t('connections.followTree'))}">${escapeHtml(chain)}</div>` : ''}`
      : '';
    this.head.innerHTML = `
      <strong>${escapeHtml(t('connections.title'))}</strong>
      <label class="muted">${escapeHtml(t('connections.groupBy'))}
        <select data-group>
          ${(['none', 'app', 'domain'] as const).map((g) => `<option value="${g}" ${g === this.groupBy ? 'selected' : ''}>${escapeHtml(t(`connections.group.${g}`))}</option>`).join('')}
        </select>
      </label>
      ${follow}`;
    this.head.querySelector<HTMLSelectElement>('[data-group]')!.onchange = (e) => {
      this.groupBy = (e.target as HTMLSelectElement).value as GroupBy;
      this.queue();
    };
    const sel = this.head.querySelector<HTMLSelectElement>('[data-follow]');
    if (sel) sel.onchange = () => {
      this.followed = sel.value || null;
      this.renderHead();
      this.onFollow?.(this.followed);
    };
  }

  private queue(): void {
    if (this.queued) return;
    this.queued = true;
    requestAnimationFrame(() => {
      this.queued = false;
      this.render();
    });
  }

  private render(): void {
    if (this.items.length === 0) {
      this.body.innerHTML = `<div class="empty">${escapeHtml(t('connections.empty'))}</div>`;
      return;
    }
    // Most recently active first: the student usually looks for what just happened.
    const sorted = [...this.items].sort((a, b) => b.lastSeen - a.lastSeen).slice(0, MAX_RENDERED);
    let html = '';
    if (this.groupBy === 'none') {
      html = sorted.map((c) => this.item(c)).join('');
    } else {
      const groups = new Map<string, ConnectionInfo[]>();
      for (const c of sorted) {
        const name = this.groupBy === 'app' ? appName(c) : baseDomain(displayName(c));
        if (!groups.has(name)) groups.set(name, []);
        groups.get(name)!.push(c);
      }
      for (const [name, list] of groups) {
        const bytes = list.reduce((s, c) => s + c.bytesFromClient + c.bytesFromServer, 0);
        html += `<div class="cl-group"><span>${escapeHtml(name)}</span><span class="muted">${list.length} · ${formatBytes(bytes)}</span></div>`;
        html += list.map((c) => this.item(c)).join('');
      }
    }
    if (this.items.length > MAX_RENDERED) html += `<div class="muted cl-more">${escapeHtml(t('connections.more', { count: this.items.length - MAX_RENDERED }))}</div>`;
    this.body.innerHTML = html;
  }

  private item(c: ConnectionInfo): string {
    const state = connectionState(c);
    const protocols = c.protocols.filter((p) => p !== c.transport).slice(0, 3);
    const bytes = c.bytesFromClient + c.bytesFromServer;
    const app = appName(c);
    const icon = c.appPid
      ? `<img class="app-icon" src="/api/apps/${c.appPid}/icon" alt="" title="${escapeHtml(app)}" onerror="this.replaceWith(Object.assign(document.createElement('span'),{className:'app-icon',textContent:'${escapeHtml(app.slice(0, 1).toUpperCase())}'}))" />`
      : `<span class="app-icon ${c.app ? '' : 'unknown'}" title="${escapeHtml(app)}">${escapeHtml(c.app ? app.slice(0, 1).toUpperCase() : '?')}</span>`;
    const marked = this.marked.has(c.key);
    return `<div class="cl-item ${c.key === this.selected ? 'selected' : ''} ${marked ? 'bookmarked' : ''}" data-key="${escapeHtml(c.key)}" title="${escapeHtml(`${app} · ${c.client.address}:${c.client.port} → ${c.server.address}:${c.server.port}`)}">
      ${icon}
      <span class="cl-name">${marked ? '<span class="star">★</span>' : ''}${escapeHtml(displayName(c))}</span>
      <span class="cl-bytes muted">${formatBytes(bytes)}</span>
      <span class="cl-badges">
        <span class="badge state-${state}">${escapeHtml(t(`connections.state.${state}`))}</span>
        <span class="badge proto">${escapeHtml(c.transport.toUpperCase())}</span>
        ${protocols.map((p) => `<span class="badge proto proto-${escapeHtml(p)}">${escapeHtml(p.toUpperCase())}</span>`).join('')}
        ${(c.retransmissions ?? 0) > 0 ? `<span class="badge warn" title="${escapeHtml(t('analysis.tcp.retransmission'))}">↻ ${c.retransmissions}</span>` : ''}
      </span>
    </div>`;
  }
}

/** Application name (A5) or "Bilinmeyen uygulama". */
export function appName(c: ConnectionInfo): string {
  return c.app ?? t('connections.unknownApp');
}

export function displayName(c: ConnectionInfo): string {
  const host = c.domain ?? c.tlsServerName ?? c.server.address;
  return c.server.port ? `${host}:${c.server.port}` : host;
}

/** "www.example.co.uk:443" → "example.co.uk" (good enough for grouping, not a public-suffix list). */
export function baseDomain(name: string): string {
  const host = name.replace(/:\d+$/, '');
  if (/^[\d.]+$/.test(host) || host.includes(':')) return host;
  const parts = host.split('.');
  const twoLevel = parts.length > 2 && parts[parts.length - 2].length <= 3 && parts[parts.length - 1].length === 2;
  return parts.slice(twoLevel ? -3 : -2).join('.');
}

/** Short state for the badge: open / handshake / closing / closed / reset / flow (UDP). */
export function connectionState(c: ConnectionInfo): 'open' | 'handshake' | 'closing' | 'closed' | 'reset' | 'flow' {
  if (c.transport !== 'tcp') return 'flow';
  if (c.reset) return 'reset';
  if (c.closed) return 'closed';
  const states = [c.clientState, c.serverState];
  if (states.some((s) => s && /Fin|Closing|LastAck|CloseWait|TimeWait/.test(s))) return 'closing';
  if (states.some((s) => s && /Syn/.test(s))) return 'handshake';
  return 'open';
}
