import { describe, expect, it } from 'vitest';
import { DEFAULT_RULES, rulesFromFile, rulesToFile } from '../src/coloring';
import { packetRowsToTable, toCsv } from '../src/tableExport';

describe('export formats', () => {
  it('turns packet rows into a table without any payload field', () => {
    const table = packetRowsToTable([{ n: 1, t: 0, src: 'a', dst: 'b', proto: 'DNS', len: 60, info: '=cmd', srcPort: 5, dstPort: 53, flags: ['SYN'] }]);
    expect(Object.keys(table[0])).not.toContain('payload');
    expect(toCsv(table)).toContain("'=cmd");
  });
  it('round-trips colour rules and rejects other files', () => {
    expect(rulesFromFile(rulesToFile(DEFAULT_RULES))?.length).toBe(DEFAULT_RULES.length);
    expect(rulesFromFile('{"rules": []}')).toBeNull();
    expect(rulesFromFile('not json')).toBeNull();
  });
});
