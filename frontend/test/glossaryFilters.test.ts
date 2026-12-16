import { describe, expect, it } from 'vitest';
import { TERM_FILTERS, countMatches, filterForTerm } from '../src/glossaryFilters';
import { parseFilter } from '../src/filter';
import type { PacketRow } from '../src/types';

const row = (over: Partial<PacketRow>): PacketRow => ({
  n: 1, t: 0, src: '10.0.0.1', dst: '10.0.0.2', proto: 'TCP', len: 60, info: '', srcPort: 50000, dstPort: 443, flags: ['ACK'], ...over,
});

describe('glossary term filters', () => {
  it('every filter parses', () => {
    for (const [id, text] of Object.entries(TERM_FILTERS)) expect(parseFilter(text).ok, id).toBe(true);
  });

  it('counts packets that carry the term', () => {
    const rows = [row({ flags: ['SYN'] }), row({ flags: ['SYN', 'ACK'] }), row({ flags: ['ACK'] }), row({ proto: 'DNS', flags: null, dstPort: 53 })];
    expect(countMatches('syn', rows)).toBe(2);
    expect(countMatches('ack', rows)).toBe(2);
    expect(countMatches('dns', rows)).toBe(1);
    expect(countMatches('subnet', rows)).toBe(0);
  });

  it('terms that are concepts have no filter', () => {
    expect(filterForTerm('subnet')).toBeNull();
    expect(filterForTerm('syn')).toBe('tcp.flags.syn == 1');
  });
});
