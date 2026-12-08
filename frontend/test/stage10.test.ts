import { describe, expect, it } from 'vitest';
import {
  addLink, addRouter, clampCost, formatDnsQueries, linkKey, moveRouter, nextRouterId, parseDnsQueries, percent, removeLink, removeRouter,
  routeText, setCost, stepIndexAt, theoryPure, theorySlotted, validBreak,
} from '../src/labExtraHelpers';
import type { Topology } from '../src/labExtraHelpers';

const base = (): Topology => ({ nodes: [{ id: 'A', x: 0, y: 0 }, { id: 'B', x: 10, y: 0 }, { id: 'C', x: 20, y: 0 }], links: [{ a: 'A', b: 'B', cost: 1 }] });

describe('topology editor', () => {
  it('names new routers with the first free letter', () => {
    expect(nextRouterId(base().nodes)).toBe('D');
    expect(nextRouterId([{ id: 'A', x: 0, y: 0 }, { id: 'C', x: 0, y: 0 }])).toBe('B');
    expect(addRouter(base(), 5.4, 6.6).nodes.at(-1)).toEqual({ id: 'D', x: 5, y: 7 });
  });

  it('keeps the number of routers within the limit', () => {
    let t = base();
    for (let i = 0; i < 30; i++) t = addRouter(t, i, i);
    expect(t.nodes).toHaveLength(12);
  });

  it('moves routers and removes them together with their links', () => {
    expect(moveRouter(base(), 'B', 50, 60).nodes[1]).toEqual({ id: 'B', x: 50, y: 60 });
    const t = removeRouter(base(), 'A');
    expect(t.nodes.map((n) => n.id)).toEqual(['B', 'C']);
    expect(t.links).toEqual([]);
    expect(removeRouter(removeRouter(base(), 'A'), 'B').nodes).toHaveLength(2);
  });

  it('adds each link once and never a link to itself', () => {
    expect(addLink(base(), 'B', 'C').links).toHaveLength(2);
    expect(addLink(base(), 'B', 'A').links).toHaveLength(1);
    expect(addLink(base(), 'A', 'A').links).toHaveLength(1);
  });

  it('changes and removes links whichever way round they are named', () => {
    expect(setCost(base(), 'B', 'A', 7).links[0]!.cost).toBe(7);
    expect(removeLink(base(), 'B', 'A').links).toEqual([]);
    expect(linkKey({ a: 'B', b: 'A' })).toBe('A-B');
  });

  it('limits costs', () => {
    expect([clampCost(0), clampCost(99), clampCost(3.6), clampCost(NaN)]).toEqual([1, 15, 4, 1]);
  });

  it('drops a break setting whose link is gone', () => {
    expect(validBreak(base(), 'A', 'B')).toEqual(['A', 'B']);
    expect(validBreak(base(), 'B', 'C')).toEqual([null, null]);
    expect(validBreak(base(), null, 'B')).toEqual([null, null]);
  });

  it('writes routes', () => {
    expect(routeText(2, 'B')).toBe('2 (B)');
    expect(routeText(16, 'B')).toBe('∞');
    expect(routeText(3, null)).toBe('∞');
  });
});

describe('dns query box', () => {
  it('reads lines and skips nonsense', () => {
    const q = parseDnsQueries('0 www.Example.com\n 5,5 a.example.org 30\nnot a query\n\n12 x.example.net');
    expect(q).toEqual([{ atS: 0, name: 'www.example.com', ttlS: 0 }, { atS: 5.5, name: 'a.example.org', ttlS: 30 }, { atS: 12, name: 'x.example.net', ttlS: 0 }]);
  });

  it('round-trips through text', () => {
    const q = [{ atS: 0, name: 'a.example.com', ttlS: 0 }, { atS: 4, name: 'b.example.com', ttlS: 9 }];
    expect(parseDnsQueries(formatDnsQueries(q))).toEqual(q);
  });

  it('accepts at most 40 queries', () => {
    expect(parseDnsQueries(Array.from({ length: 60 }, (_, i) => `${i} a.example.com`).join('\n'))).toHaveLength(40);
  });
});

describe('small helpers', () => {
  it('computes percentages inside the range', () => {
    expect([percent(5, 10), percent(20, 10), percent(-1, 10), percent(1, 0)]).toEqual([50, 100, 0, 0]);
  });

  it('knows the textbook ALOHA curves', () => {
    expect(theorySlotted(1)).toBeCloseTo(0.368, 3);
    expect(theoryPure(0.5)).toBeCloseTo(0.184, 3);
  });

  it('finds the step that is current at a time', () => {
    expect(stepIndexAt([1, 3, 5], 0)).toBeNull();
    expect(stepIndexAt([1, 3, 5], 3)).toBe(1);
    expect(stepIndexAt([1, 3, 5], 99)).toBe(2);
  });
});
