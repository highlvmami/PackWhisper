import { describe, expect, it } from 'vitest';
import { escapeHtml, flagBadge, formatBytes, formatDuration, relativeTime, rowClass } from '../src/format';

describe('format', () => {
  it('formats bytes with binary units', () => {
    expect(formatBytes(0)).toBe('0 B');
    expect(formatBytes(1536)).toBe('1.5 KB');
    expect(formatBytes(5 * 1024 * 1024)).toBe('5.0 MB');
  });

  it('shows time relative to the first packet with microsecond precision', () => {
    expect(relativeTime(1000, 1000)).toBe('0.000000');
    expect(relativeTime(2234.567, 1000)).toBe('1.234567');
  });

  it('names the handshake flag combinations like the textbook', () => {
    expect(flagBadge(['SYN'])).toBe('SYN');
    expect(flagBadge(['SYN', 'ACK'])).toBe('SYN-ACK');
    expect(flagBadge(['FIN', 'ACK'])).toBe('FIN-ACK');
    expect(flagBadge(['PSH', 'ACK'])).toBe('PSH-ACK');
    expect(flagBadge(null)).toBeNull();
  });

  it('colours rows by meaning', () => {
    expect(rowClass('TCP', ['SYN'])).toBe('row-handshake');
    expect(rowClass('TCP', ['RST', 'ACK'])).toBe('row-rst');
    expect(rowClass('TCP', ['FIN', 'ACK'])).toBe('row-fin');
    expect(rowClass('UDP', null)).toBe('row-udp');
  });

  it('escapes HTML so packet text can never inject markup', () => {
    expect(escapeHtml('<script>"x"&\'y\'</script>')).toBe('&lt;script&gt;&quot;x&quot;&amp;&#39;y&#39;&lt;/script&gt;');
  });

  it('formats remaining time', () => {
    expect(formatDuration(5)).toBe('5 sn');
    expect(formatDuration(75)).toBe('1 dk 15 sn');
  });
});

import { hasProblem, notesPrefix } from '../src/format';

describe('analysis notes', () => {
  it('translates note keys and keeps counts', () => {
    const dict: Record<string, string> = { 'analysis.tcp.dupAck': 'Yinelenen ACK', 'analysis.tcp.retransmission': 'Yeniden gönderim' };
    expect(notesPrefix(['tcp.retransmission', 'tcp.dupAck#2'], (k) => dict[k] ?? k)).toBe('[Yeniden gönderim] [Yinelenen ACK #2] ');
    expect(notesPrefix(null, (k) => k)).toBe('');
  });

  it('marks problems but not window updates', () => {
    expect(hasProblem(['tcp.retransmission'])).toBe(true);
    expect(hasProblem(['tcp.windowUpdate'])).toBe(false);
    expect(hasProblem(undefined)).toBe(false);
  });
});
