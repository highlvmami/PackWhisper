// G2 — playback clock. The timeline shows the session from its first to its last packet;
// the playhead decides what the time-based views (arrow diagram, ...) show. In live mode the
// playhead follows the newest packet until the user scrubs or pauses ("back to live" returns).
// The clock gets "now" injected so tests can drive it deterministically.

export const SPEEDS = [0.25, 0.5, 1, 2] as const;
export type Speed = (typeof SPEEDS)[number];

export class Playback {
  /** Capture time range (ms since epoch). */
  start = 0;
  end = 0;
  /** Playhead in capture time (ms). */
  position = 0;
  playing = false;
  /** True: the playhead sticks to the end while new packets arrive. */
  following = true;
  speed: Speed = 1;
  private lastTick: number | null = null;
  private readonly listeners = new Set<() => void>();

  constructor(private readonly now: () => number = () => performance.now()) {}

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  reset(): void {
    this.start = this.end = this.position = 0;
    this.playing = false;
    this.following = true;
    this.lastTick = null;
    this.emit();
  }

  /** New data extends the timeline. */
  extend(t: number): void {
    if (this.start === 0 || t < this.start) this.start = t;
    if (t > this.end) this.end = t;
    if (this.following) this.position = this.end;
    this.emit();
  }

  get atEnd(): boolean {
    return this.position >= this.end;
  }

  /** 0..1 position of the playhead on the timeline. */
  get fraction(): number {
    return this.end > this.start ? (this.position - this.start) / (this.end - this.start) : 1;
  }

  seek(t: number): void {
    this.position = Math.min(this.end, Math.max(this.start, t));
    this.following = false;
    this.emit();
  }

  seekFraction(f: number): void {
    this.seek(this.start + (this.end - this.start) * Math.min(1, Math.max(0, f)));
  }

  play(): void {
    if (this.atEnd) {
      // Replay from the beginning, like a video player.
      this.position = this.start;
    }
    this.playing = true;
    this.following = false;
    this.lastTick = this.now();
    this.emit();
  }

  pause(): void {
    this.playing = false;
    this.following = false;
    this.lastTick = null;
    this.emit();
  }

  toggle(): void {
    if (this.playing) this.pause();
    else this.play();
  }

  goLive(): void {
    this.following = true;
    this.playing = false;
    this.position = this.end;
    this.emit();
  }

  setSpeed(speed: Speed): void {
    this.speed = speed;
    this.emit();
  }

  /** Steps to the previous/next of the given (sorted) moments, e.g. packet times. */
  step(times: readonly number[], direction: 1 | -1): void {
    if (times.length === 0) return;
    let target: number | undefined;
    if (direction > 0) target = times.find((t) => t > this.position + 1e-6);
    else for (let i = times.length - 1; i >= 0; i--) if (times[i] < this.position - 1e-6) { target = times[i]; break; }
    this.playing = false;
    if (target !== undefined) this.seek(target);
    else this.seek(direction > 0 ? this.end : this.start);
  }

  /** Advances the playhead; called every animation frame while playing. */
  tick(): void {
    if (!this.playing) return;
    const now = this.now();
    const elapsed = this.lastTick === null ? 0 : now - this.lastTick;
    this.lastTick = now;
    this.position = Math.min(this.end, this.position + elapsed * this.speed);
    if (this.position >= this.end) this.playing = false;
    this.emit();
  }

  private emit(): void {
    this.listeners.forEach((l) => l());
  }
}
