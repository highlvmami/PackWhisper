// G5 — visual export: SVG, PNG and an animated GIF of the arrow diagram.
// Charts are plain SVG; styles that come from CSS classes are copied into the file as
// attributes first, so the exported image looks the same outside the app.
import { applyPalette, GIFEncoder, quantize } from 'gifenc';

const STYLE_PROPS = [
  'fill', 'fill-opacity', 'stroke', 'stroke-width', 'stroke-dasharray', 'stroke-linejoin', 'stroke-linecap', 'opacity',
  'font-family', 'font-size', 'font-weight', 'text-anchor', 'paint-order', 'color', 'visibility', 'display',
] as const;

const SVG_NS = 'http://www.w3.org/2000/svg';

/**
 * Copies the computed style of every element onto the element itself. The SVG is attached
 * off-screen while this runs, because detached nodes have no computed style.
 */
export function inlineStyles(svg: SVGSVGElement): SVGSVGElement {
  const host = document.createElement('div');
  host.style.cssText = 'position:fixed;left:-100000px;top:0;visibility:hidden;pointer-events:none';
  const clone = svg.cloneNode(true) as SVGSVGElement;
  host.appendChild(clone);
  document.body.appendChild(host);
  try {
    for (const el of [clone, ...clone.querySelectorAll<SVGElement>('*')]) {
      const computed = getComputedStyle(el);
      for (const prop of STYLE_PROPS) {
        const value = computed.getPropertyValue(prop);
        if (value) el.style.setProperty(prop, value);
      }
    }
  } finally {
    host.remove();
  }
  return clone;
}

export interface ImageSize {
  width: number;
  height: number;
}

export function svgSize(svg: SVGSVGElement): ImageSize {
  const width = Number(svg.getAttribute('width')) || svg.viewBox.baseVal?.width || 800;
  const height = Number(svg.getAttribute('height')) || svg.viewBox.baseVal?.height || 600;
  return { width: Math.ceil(width), height: Math.ceil(height) };
}

/** Self-contained SVG text with a solid background (so it is readable on any page). */
export function svgToString(svg: SVGSVGElement, background: string): string {
  const clone = inlineStyles(svg);
  const { width, height } = svgSize(clone);
  clone.setAttribute('xmlns', SVG_NS);
  clone.setAttribute('width', String(width));
  clone.setAttribute('height', String(height));
  if (!clone.getAttribute('viewBox')) clone.setAttribute('viewBox', `0 0 ${width} ${height}`);
  const rect = document.createElementNS(SVG_NS, 'rect');
  rect.setAttribute('width', '100%');
  rect.setAttribute('height', '100%');
  rect.setAttribute('fill', background);
  clone.insertBefore(rect, clone.firstChild);
  return new XMLSerializer().serializeToString(clone);
}

function loadImage(svgText: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const image = new Image();
    image.onload = () => resolve(image);
    image.onerror = () => reject(new Error('svg render failed'));
    image.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svgText)}`;
  });
}

/** Rasterises SVG text to a canvas at `scale`× (2 = sharp on high-DPI screens). */
export async function svgTextToCanvas(svgText: string, size: ImageSize, scale: number): Promise<HTMLCanvasElement> {
  const image = await loadImage(svgText);
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(size.width * scale);
  canvas.height = Math.round(size.height * scale);
  const context = canvas.getContext('2d')!;
  context.drawImage(image, 0, 0, canvas.width, canvas.height);
  return canvas;
}

export async function svgToPngBlob(svg: SVGSVGElement, background: string, scale = 2): Promise<Blob> {
  const text = svgToString(svg, background);
  const canvas = await svgTextToCanvas(text, svgSize(svg), scale);
  return new Promise((resolve, reject) => canvas.toBlob((b) => (b ? resolve(b) : reject(new Error('png failed'))), 'image/png'));
}

export function saveBlob(blob: Blob, fileName: string): void {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = fileName;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}

export function saveSvg(svg: SVGSVGElement, fileName: string, background: string): void {
  saveBlob(new Blob([svgToString(svg, background)], { type: 'image/svg+xml' }), fileName);
}

export async function savePng(svg: SVGSVGElement, fileName: string, background: string): Promise<void> {
  saveBlob(await svgToPngBlob(svg, background), fileName);
}

/** "arrows-example.com" → "arrows-example.com.png"; characters Windows forbids are replaced. */
export function safeFileName(base: string, extension: string): string {
  const cleaned = base.replace(/[<>:"/\\|?*\x00-\x1f]/g, '_').replace(/\s+/g, ' ').trim().slice(0, 80);
  return `${cleaned || 'packwhisper'}.${extension}`;
}

export interface GifOptions {
  /** Frame positions to render, in order. */
  positions: number[];
  /** Puts the view at the position and returns its SVG once drawn. */
  frame: (position: number) => Promise<SVGSVGElement | null>;
  background: string;
  /** Pixel width of the GIF; height follows the first frame. */
  width?: number;
  /** Per-frame delay in ms. */
  delay?: number;
  /** Called after each frame (0..1) so the UI can show progress; return false to cancel. */
  progress?: (fraction: number) => boolean | void;
}

/** G5: animated GIF of a view over time (used for the arrow diagram playing back). */
export async function makeGif(o: GifOptions): Promise<Blob | null> {
  const gif = GIFEncoder();
  let size: ImageSize | null = null;
  let scale = 1;
  const holdLast = 12; // hold the final frame for a moment
  for (let i = 0; i < o.positions.length; i++) {
    const svg = await o.frame(o.positions[i]);
    if (!svg) continue;
    if (!size) {
      const natural = svgSize(svg);
      const target = Math.min(o.width ?? 900, natural.width);
      scale = target / natural.width;
      size = { width: Math.round(natural.width * scale), height: Math.round(natural.height * scale) };
    }
    const text = svgToString(svg, o.background);
    const naturalSize = svgSize(svg);
    const canvas = await svgTextToCanvas(text, naturalSize, scale);
    // Later frames can be taller as arrows are added: crop/pad to the first frame's size.
    const out = document.createElement('canvas');
    out.width = size.width;
    out.height = size.height;
    const context = out.getContext('2d', { willReadFrequently: true })!;
    context.fillStyle = o.background;
    context.fillRect(0, 0, out.width, out.height);
    context.drawImage(canvas, 0, 0);
    const { data } = context.getImageData(0, 0, out.width, out.height);
    const palette = quantize(data, 128);
    const index = applyPalette(data, palette);
    const last = i === o.positions.length - 1;
    gif.writeFrame(index, out.width, out.height, { palette, delay: (o.delay ?? 120) * (last ? holdLast : 1), repeat: 0 });
    if (o.progress?.((i + 1) / o.positions.length) === false) return null;
  }
  if (!size) return null;
  gif.finish();
  const bytes = gif.bytes();
  return new Blob([bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer], { type: 'image/gif' });
}

/** Evenly spaced positions between two times, at most `max` of them. */
export function framePositions(from: number, to: number, max = 40): number[] {
  if (to <= from) return [to];
  const n = Math.min(max, 40);
  return Array.from({ length: n }, (_, i) => from + ((to - from) * (i + 1)) / n);
}
