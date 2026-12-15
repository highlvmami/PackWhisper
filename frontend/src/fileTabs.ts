// Item 21: the files opened in this window, as tabs. Only one file is analysed at a time; a tab reopens its file.
export interface FileTab { id: number; name: string; file?: File; path?: string }

export class FileTabs {
  private tabs: FileTab[] = [];
  private nextId = 1;
  activeId: number | null = null;

  get all(): readonly FileTab[] { return this.tabs; }

  /** Opens (or re-activates) a tab for this file. A file with the same path, or the same name and size, reuses its tab. */
  add(entry: { name: string; file?: File; path?: string }): FileTab {
    const same = this.tabs.find((t) => (entry.path && t.path === entry.path) || (entry.file && t.file && t.file.name === entry.file.name && t.file.size === entry.file.size));
    if (same) { this.activeId = same.id; return same; }
    const tab: FileTab = { id: this.nextId++, ...entry };
    this.tabs.push(tab);
    this.activeId = tab.id;
    return tab;
  }

  /** Removes a tab and returns the tab to show next (the neighbour), or null when it was not the active one or none is left. */
  close(id: number): FileTab | null {
    const i = this.tabs.findIndex((t) => t.id === id);
    if (i < 0) return null;
    this.tabs.splice(i, 1);
    if (this.activeId !== id) return null;
    const next = this.tabs[Math.min(i, this.tabs.length - 1)] ?? null;
    this.activeId = next?.id ?? null;
    return next;
  }

  clearActive(): void { this.activeId = null; }
  get(id: number): FileTab | undefined { return this.tabs.find((t) => t.id === id); }
}
