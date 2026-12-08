// P12 — one small, consistent icon set (16 px, 1.5 px strokes, currentColor), drawn for
// PackWhisper so no icon font or extra dependency is needed.

const paths: Record<string, string> = {
  check: '<path d="M3 8.5l3 3 7-7"/>',
  menu: '<path d="M2.5 4h11M2.5 8h11M2.5 12h11"/>',
  bookmark: '<path d="M4 2.5h8v11l-4-3-4 3z"/>',
  open: '<path d="M2 4.5h4l1.5 1.5H14v6.5a1 1 0 0 1-1 1H3a1 1 0 0 1-1-1z"/><path d="M2 6.5h12"/>',
  save: '<path d="M3 2.5h8l2.5 2.5v8.5H3z"/><path d="M5.5 2.5v3h5v-3M5 13.5v-4h6v4"/>',
  export: '<path d="M8 2v8M5 5l3-3 3 3"/><path d="M3 9.5v3.5h10V9.5"/>',
  start: '<circle cx="8" cy="8" r="5.5"/><circle cx="8" cy="8" r="2.5" fill="currentColor" stroke="none"/>',
  pause: '<path d="M6 4v8M10 4v8"/>',
  stop: '<rect x="4" y="4" width="8" height="8" rx="1"/>',
  refresh: '<path d="M13 8a5 5 0 1 1-1.5-3.6"/><path d="M13 2.5v3h-3"/>',
  filter: '<path d="M2.5 3h11l-4.2 5v4.5l-2.6 1V8z"/>',
  settings: '<circle cx="8" cy="8" r="2"/><path d="M8 1.8v1.7M8 12.5v1.7M1.8 8h1.7M12.5 8h1.7M3.6 3.6l1.2 1.2M11.2 11.2l1.2 1.2M3.6 12.4l1.2-1.2M11.2 4.8l1.2-1.2"/>',
  theme: '<circle cx="8" cy="8" r="5.5"/><path d="M8 2.5a5.5 5.5 0 0 1 0 11z" fill="currentColor"/>',
  help: '<circle cx="8" cy="8" r="5.5"/><path d="M6.3 6.3a1.8 1.8 0 1 1 2.4 1.7c-.5.2-.7.6-.7 1.1v.4"/><circle cx="8" cy="11.3" r=".4" fill="currentColor"/>',
  search: '<circle cx="7" cy="7" r="4"/><path d="M10 10l3.5 3.5"/>',
  star: '<path d="M8 2.2l1.8 3.7 4 .6-2.9 2.8.7 4L8 11.4l-3.6 1.9.7-4L2.2 6.5l4-.6z"/>',
  copy: '<rect x="5" y="5" width="8.5" height="8.5" rx="1"/><path d="M3 10.5V3a.5.5 0 0 1 .5-.5H11"/>',
  columns: '<rect x="2.5" y="3" width="11" height="10" rx="1"/><path d="M6.2 3v10M9.8 3v10"/>',
  palette: '<path d="M8 2.5a5.5 5.5 0 1 0 0 11c.9 0 1.2-.7.8-1.4-.4-.8.1-1.6 1-1.6h1.4A2.3 2.3 0 0 0 13.5 8 5.5 5.5 0 0 0 8 2.5z"/><circle cx="5.3" cy="7" r=".6" fill="currentColor"/><circle cx="7.6" cy="5" r=".6" fill="currentColor"/><circle cx="10.4" cy="5.8" r=".6" fill="currentColor"/>',
  panelLeft: '<rect x="2.5" y="3" width="11" height="10" rx="1"/><path d="M6 3v10"/>',
  panelRight: '<rect x="2.5" y="3" width="11" height="10" rx="1"/><path d="M10 3v10"/>',
  timeline: '<path d="M2.5 12.5h11"/><path d="M4 12.5V9M6.5 12.5V5M9 12.5V7.5M11.5 12.5V4"/>',
  zoomIn: '<circle cx="7" cy="7" r="4"/><path d="M10 10l3.5 3.5M5.3 7h3.4M7 5.3v3.4"/>',
  zoomOut: '<circle cx="7" cy="7" r="4"/><path d="M10 10l3.5 3.5M5.3 7h3.4"/>',
  keyboard: '<rect x="1.8" y="4" width="12.4" height="8" rx="1"/><path d="M4 6.5h.5M6.5 6.5H7M9 6.5h.5M11.5 6.5h.5M5 9.5h6"/>',
  chart: '<path d="M2.5 13.5h11M4.5 11V8M7.5 11V4M10.5 11V6M13 11V9"/>',
  info: '<circle cx="8" cy="8" r="5.5"/><path d="M8 7.2v3.6"/><circle cx="8" cy="5.2" r=".4" fill="currentColor"/>',
  close: '<path d="M4 4l8 8M12 4l-8 8"/>',
  command: '<path d="M5.5 3.5a2 2 0 1 0 0 4h5a2 2 0 1 0 0-4v9a2 2 0 1 0 0-4h-5a2 2 0 1 0 0 4z"/>',
  file: '<path d="M4 2h5l3.5 3.5V14H4z"/><path d="M9 2v3.5h3.5"/>',
  arrows: '<path d="M3 2.5v11M13 2.5v11"/><path d="M3 5l10 2M13 9l-10 2"/>',
  link: '<path d="M7 9a2.5 2.5 0 0 0 3.5 0l2-2A2.5 2.5 0 0 0 9 3.5l-.7.7"/><path d="M9 7a2.5 2.5 0 0 0-3.5 0l-2 2A2.5 2.5 0 0 0 7 12.5l.7-.7"/>',
};

export type IconName = keyof typeof paths;

/** Inline SVG for an icon; decorative (aria-hidden) because buttons carry their own label. */
export function icon(name: string, size = 16): string {
  const body = paths[name];
  if (!body) return '';
  return `<svg class="icon" width="${size}" height="${size}" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${body}</svg>`;
}

export const ICON_NAMES = Object.keys(paths);
