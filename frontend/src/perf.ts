// H6 — performance mode: fewer animations and cheaper charts on weak hardware.
// 'auto' turns itself on when the UI measurably struggles (see FrameMonitor).

export type PerformanceMode = 'auto' | 'on' | 'off';

export interface PerfSettings {
  /** Refresh period of live charts (ms). */
  chartIntervalMs: number;
  /** Draw curved, animated map arcs and the graticule. */
  fancyMap: boolean;
  /** Most server nodes in the connection graph. */
  maxGraphServers: number;
  /** Use CSS transitions and keyframes. */
  animations: boolean;
}

const NORMAL: PerfSettings = { chartIntervalMs: 1000, fancyMap: true, maxGraphServers: 60, animations: true };
const REDUCED: PerfSettings = { chartIntervalMs: 4000, fancyMap: false, maxGraphServers: 25, animations: false };

export function perfSettings(reduced: boolean): PerfSettings {
  return reduced ? REDUCED : NORMAL;
}

/** Is the reduced profile active for this mode? `auto` follows what the monitor detected. */
export function isReduced(mode: PerformanceMode, autoDetected: boolean, prefersReducedMotion: boolean): boolean {
  if (mode === 'on') return true;
  if (mode === 'off') return false;
  return autoDetected || prefersReducedMotion;
}

/**
 * Watches frame times. When most frames in a window of `windowFrames` took longer than
 * `slowMs` (≈ below 25 fps), the UI is struggling and `onSlow` fires once.
 */
export class FrameMonitor {
  private last: number | null = null;
  private slow = 0;
  private total = 0;
  private fired = false;

  constructor(
    private readonly onSlow: () => void,
    private readonly slowMs = 40,
    private readonly windowFrames = 90,
    private readonly share = 0.6,
  ) {}

  /** Call once per animation frame with a timestamp in ms. */
  frame(now: number): void {
    if (this.fired) return;
    if (this.last !== null) {
      const delta = now - this.last;
      // A background tab pauses frames for seconds: not a sign of a slow machine.
      if (delta < 1000) {
        this.total++;
        if (delta > this.slowMs) this.slow++;
      }
    }
    this.last = now;
    if (this.total >= this.windowFrames) {
      if (this.slow / this.total >= this.share) {
        this.fired = true;
        this.onSlow();
      }
      this.slow = 0;
      this.total = 0;
    }
  }
}
