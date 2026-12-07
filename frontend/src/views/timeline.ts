// G2 — bottom timeline: play/pause, 0.25x–2x, step back/forward, a draggable time axis with a
// packet-density histogram, and "back to live" while capturing.
import { t } from '../i18n';
import { escapeHtml } from '../format';
import { SPEEDS, type Playback, type Speed } from '../playback';

export class Timeline {
  private times: () => readonly number[] = () => [];
  private live = false;
  private dragging = false;
  private queued = false;
  private readonly canvas: HTMLCanvasElement;
  private readonly controls: HTMLElement;
  private readonly clock: HTMLElement;

  constructor(host: HTMLElement, private readonly playback: Playback, private readonly stepTimes: () => readonly number[]) {
    host.classList.add('timeline');
    host.innerHTML = `<div class="tl-controls"></div><canvas class="tl-canvas" height="40"></canvas><div class="tl-clock"></div>`;
    this.controls = host.querySelector('.tl-controls')!;
    this.canvas = host.querySelector('canvas')!;
    this.clock = host.querySelector('.tl-clock')!;

    const seekTo = (e: PointerEvent) => {
      const rect = this.canvas.getBoundingClientRect();
      playback.seekFraction((e.clientX - rect.left) / rect.width);
    };
    this.canvas.addEventListener('pointerdown', (e) => {
      this.dragging = true;
      this.canvas.setPointerCapture(e.pointerId);
      playback.pause();
      seekTo(e);
    });
    this.canvas.addEventListener('pointermove', (e) => { if (this.dragging) seekTo(e); });
    this.canvas.addEventListener('pointerup', () => { this.dragging = false; });
    playback.onChange(() => this.queue());
    new ResizeObserver(() => this.queue()).observe(this.canvas);
    this.renderControls();
  }

  setTimes(times: () => readonly number[]): void {
    this.times = times;
    this.queue();
  }

  setLive(live: boolean): void {
    if (live === this.live) return;
    this.live = live;
    this.renderControls();
  }

  retranslate(): void {
    this.renderControls();
  }

  /** Canvas colours come from CSS variables, so a theme switch needs a repaint (G3). */
  redraw(): void {
    this.queue();
  }

  stepBack(): void { this.playback.step(this.stepTimes(), -1); }
  stepForward(): void { this.playback.step(this.stepTimes(), 1); }

  private renderControls(): void {
    const p = this.playback;
    this.controls.innerHTML = `
      <button type="button" class="ghost icon" data-act="back" title="${escapeHtml(t('timeline.stepBack'))}">⏮</button>
      <button type="button" class="icon" data-act="play" title="${escapeHtml(t(p.playing ? 'timeline.pause' : 'timeline.play'))}">${p.playing ? '⏸' : '▶'}</button>
      <button type="button" class="ghost icon" data-act="forward" title="${escapeHtml(t('timeline.stepForward'))}">⏭</button>
      <select data-speed title="${escapeHtml(t('timeline.speed'))}">
        ${SPEEDS.map((s) => `<option value="${s}" ${s === p.speed ? 'selected' : ''}>${s.toLocaleString()}x</option>`).join('')}
      </select>
      ${this.live ? `<button type="button" class="ghost live-btn ${p.following ? 'on' : ''}" data-act="live">● ${escapeHtml(t('timeline.live'))}</button>` : ''}`;
    this.controls.querySelectorAll<HTMLButtonElement>('[data-act]').forEach((b) => {
      b.onclick = () => {
        if (b.dataset.act === 'play') p.toggle();
        if (b.dataset.act === 'back') this.stepBack();
        if (b.dataset.act === 'forward') this.stepForward();
        if (b.dataset.act === 'live') p.goLive();
      };
    });
    this.controls.querySelector<HTMLSelectElement>('[data-speed]')!.onchange = (e) =>
      p.setSpeed(Number((e.target as HTMLSelectElement).value) as Speed);
  }

  private lastPlaying: boolean | null = null;
  private lastFollowing: boolean | null = null;

  private queue(): void {
    if (this.queued) return;
    this.queued = true;
    requestAnimationFrame(() => {
      this.queued = false;
      this.render();
    });
  }

  private render(): void {
    const p = this.playback;
    if (p.playing !== this.lastPlaying || p.following !== this.lastFollowing) {
      this.lastPlaying = p.playing;
      this.lastFollowing = p.following;
      this.renderControls();
    }
    const total = Math.max(0, (p.end - p.start) / 1000);
    const at = Math.max(0, (p.position - p.start) / 1000);
    this.clock.textContent = `${at.toFixed(3)} s / ${total.toFixed(3)} s`;

    const canvas = this.canvas;
    const width = canvas.clientWidth;
    if (width === 0) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = width * dpr;
    canvas.height = 40 * dpr;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.scale(dpr, dpr);
    const style = getComputedStyle(canvas);
    ctx.fillStyle = style.getPropertyValue('--tl-bg') || '#222';
    ctx.fillRect(0, 0, width, 40);

    // Packet density histogram.
    const times = this.times();
    if (times.length > 0 && p.end > p.start) {
      const buckets = new Array<number>(Math.max(1, Math.floor(width / 3))).fill(0);
      for (const tm of times) {
        const i = Math.min(buckets.length - 1, Math.max(0, Math.floor(((tm - p.start) / (p.end - p.start)) * buckets.length)));
        buckets[i]++;
      }
      const max = Math.max(...buckets);
      ctx.fillStyle = style.getPropertyValue('--tl-bar') || '#4a8';
      const bw = width / buckets.length;
      buckets.forEach((count, i) => {
        if (count === 0) return;
        const h = Math.max(2, (Math.log1p(count) / Math.log1p(max)) * 34);
        ctx.fillRect(i * bw, 40 - h, Math.max(1, bw - 1), h);
      });
    }
    // Playhead.
    const x = p.fraction * width;
    ctx.fillStyle = style.getPropertyValue('--tl-head') || '#fff';
    ctx.fillRect(Math.min(width - 2, Math.max(0, x - 1)), 0, 2, 40);
  }
}
