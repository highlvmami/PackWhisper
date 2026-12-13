import { describe, expect, it } from 'vitest';
import trJson from '../../content/i18n/tr.json';
import enJson from '../../content/i18n/en.json';
import { cardPosition, TOUR_STEPS } from '../src/tour';

const load = (lang: string): any => (lang === 'tr' ? trJson : enJson);

describe('tour', () => {
  it('has text for every step in both languages', () => {
    for (const lang of ['tr', 'en']) {
      const j = load(lang);
      for (const s of TOUR_STEPS) {
        expect(j.tour[s.key]?.title, `${lang} ${s.key} title`).toBeTruthy();
        expect(j.tour[s.key]?.text, `${lang} ${s.key} text`).toBeTruthy();
      }
    }
  });

  it('keeps the card inside the window', () => {
    const view = { width: 1000, height: 700 };
    const card = { width: 380, height: 160 };
    const nearBottomRight = cardPosition({ left: 900, top: 650, right: 990, bottom: 690, width: 90, height: 40, x: 900, y: 650, toJSON: () => ({}) } as DOMRect, card, view);
    expect(nearBottomRight.left + card.width).toBeLessThanOrEqual(view.width);
    expect(nearBottomRight.top + card.height).toBeLessThanOrEqual(view.height);
    const centred = cardPosition(null, card, view);
    expect(centred.left).toBeGreaterThan(0);
  });

  it('knows every demo capture in both languages', () => {
    for (const lang of ['tr', 'en']) {
      const j = load(lang);
      for (const id of ['web-visit', 'protocol-mix', 'lossy-download', 'ipv6-handshake']) {
        expect(j.demo.items[id]?.name).toBeTruthy();
      }
    }
  });
});
