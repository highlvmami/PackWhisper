import { describe, expect, it } from 'vitest';
import { FileTabs } from '../src/fileTabs';

describe('file tabs', () => {
  it('reuses the tab of a file that is opened again', () => {
    const tabs = new FileTabs();
    const a = tabs.add({ name: 'a.pcap', path: 'C:\\a.pcap' });
    tabs.add({ name: 'b.pcap', path: 'C:\\b.pcap' });
    expect(tabs.add({ name: 'a.pcap', path: 'C:\\a.pcap' }).id).toBe(a.id);
    expect(tabs.all).toHaveLength(2);
    expect(tabs.activeId).toBe(a.id);
  });
  it('shows the neighbour when the active tab closes, and nothing when the last one closes', () => {
    const tabs = new FileTabs();
    const a = tabs.add({ name: 'a', path: 'a' });
    const b = tabs.add({ name: 'b', path: 'b' });
    expect(tabs.close(b.id)?.id).toBe(a.id);
    expect(tabs.close(a.id)).toBeNull();
    expect(tabs.activeId).toBeNull();
  });
  it('does not switch when a background tab closes', () => {
    const tabs = new FileTabs();
    const a = tabs.add({ name: 'a', path: 'a' });
    tabs.add({ name: 'b', path: 'b' });
    expect(tabs.close(a.id)).toBeNull();
  });
});
