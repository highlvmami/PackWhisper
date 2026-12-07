// P15 — panel layout: widths and visibility of the side panels and the timeline. Applied
// as CSS variables on the workspace and saved with the settings.

export interface Layout {
  leftWidth: number;
  rightWidth: number;
  leftVisible: boolean;
  rightVisible: boolean;
  timelineVisible: boolean;
}

export const DEFAULT_LAYOUT: Layout = { leftWidth: 270, rightWidth: 290, leftVisible: true, rightVisible: true, timelineVisible: true };

export const LIMITS = { left: [160, 800], right: [180, 900] } as const;

export function clampLayout(l: Partial<Layout> | null | undefined): Layout {
  const merged = { ...DEFAULT_LAYOUT, ...(l ?? {}) };
  const clamp = (v: number, [min, max]: readonly [number, number]) => Math.round(Math.min(max, Math.max(min, Number.isFinite(v) ? v : min)));
  return { ...merged, leftWidth: clamp(merged.leftWidth, LIMITS.left), rightWidth: clamp(merged.rightWidth, LIMITS.right) };
}

export function applyLayout(workspace: HTMLElement, timeline: HTMLElement, l: Layout): void {
  workspace.style.setProperty('--left-width', l.leftVisible ? `${l.leftWidth}px` : '0px');
  workspace.style.setProperty('--right-width', l.rightVisible ? `${l.rightWidth}px` : '0px');
  workspace.classList.toggle('no-left', !l.leftVisible);
  workspace.classList.toggle('no-right', !l.rightVisible);
  timeline.hidden = !l.timelineVisible;
}

/**
 * Drag handle between two panels. `side` says which panel it resizes; `onChange` gets the
 * new width while dragging, `onDone` once at the end (to save).
 */
export function makeSplitter(handle: HTMLElement, side: 'left' | 'right', current: () => number, onChange: (w: number) => void, onDone: () => void): void {
  handle.setAttribute('role', 'separator');
  handle.setAttribute('aria-orientation', 'vertical');
  handle.tabIndex = 0;
  handle.addEventListener('pointerdown', (e) => {
    e.preventDefault();
    handle.setPointerCapture(e.pointerId);
    const startX = e.clientX;
    const startWidth = current();
    const move = (m: PointerEvent) => onChange(startWidth + (side === 'left' ? m.clientX - startX : startX - m.clientX));
    const up = () => {
      handle.removeEventListener('pointermove', move);
      handle.removeEventListener('pointerup', up);
      onDone();
    };
    handle.addEventListener('pointermove', move);
    handle.addEventListener('pointerup', up);
  });
  // Keyboard resizing for accessibility (P17): ←/→ by 20 px.
  handle.addEventListener('keydown', (e) => {
    if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
    e.preventDefault();
    const delta = (e.key === 'ArrowRight' ? 20 : -20) * (side === 'left' ? 1 : -1);
    onChange(current() + delta);
    onDone();
  });
}
