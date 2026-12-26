export interface EditorNavigationLocation {
  rootPath: string;
  relativePath: string;
  lineNumber: number;
  column: number;
}

export interface EditorNavigationHistoryOptions {
  /** Maximum number of back entries retained. Defaults to 80. */
  limit?: number;
  /** Minimum same-file line jump required to push a new history entry. Defaults to 10. */
  sameFileLineThreshold?: number;
}

function normalizeLocation(loc: EditorNavigationLocation): EditorNavigationLocation {
  return {
    rootPath: loc.rootPath,
    relativePath: loc.relativePath,
    lineNumber: Math.max(1, Math.floor(loc.lineNumber || 1)),
    column: Math.max(1, Math.floor(loc.column || 1)),
  };
}

function isSameFile(a: EditorNavigationLocation, b: EditorNavigationLocation): boolean {
  return a.rootPath === b.rootPath && a.relativePath === b.relativePath;
}

function isSamePoint(a: EditorNavigationLocation, b: EditorNavigationLocation): boolean {
  return isSameFile(a, b) && a.lineNumber === b.lineNumber && a.column === b.column;
}

/**
 * Tracks file switches, go-to-definition/search jumps, and large in-file cursor jumps
 * so mouse Back/Forward buttons and Alt+Left/Right behave like a native IDE.
 */
export class EditorNavigationHistory {
  private readonly limit: number;
  private readonly sameFileLineThreshold: number;
  private backStack: EditorNavigationLocation[] = [];
  private forwardStack: EditorNavigationLocation[] = [];
  private current: EditorNavigationLocation | null = null;
  private navigating = false;

  constructor(options: EditorNavigationHistoryOptions = {}) {
    this.limit = Math.max(1, options.limit ?? 80);
    this.sameFileLineThreshold = Math.max(1, options.sameFileLineThreshold ?? 10);
  }

  get canGoBack(): boolean {
    return this.backStack.length > 0;
  }

  get canGoForward(): boolean {
    return this.forwardStack.length > 0;
  }

  get isNavigating(): boolean {
    return this.navigating;
  }

  get currentLocation(): EditorNavigationLocation | null {
    return this.current ? { ...this.current } : null;
  }

  /**
   * Records a location visit.
   * - `explicit: true` (e.g. switching files, go-to-definition, search jump) always pushes
   *   the previous anchor when moving to another file or across lines.
   * - `explicit: false` (e.g. cursor movement while editing) only pushes when crossing files
   *   or jumping by at least `sameFileLineThreshold` lines; small edits slide the current anchor.
   */
  record(location: EditorNavigationLocation, options: { explicit?: boolean } = {}): void {
    if (this.navigating) return;
    const next = normalizeLocation(location);
    if (!this.current) {
      this.current = next;
      return;
    }
    if (isSamePoint(this.current, next)) return;

    const sameFile = isSameFile(this.current, next);
    const lineDelta = Math.abs(next.lineNumber - this.current.lineNumber);
    const shouldPush =
      !sameFile ||
      (options.explicit === true && lineDelta >= 1) ||
      lineDelta >= this.sameFileLineThreshold;

    if (shouldPush) {
      this.pushBack(this.current);
      this.forwardStack = [];
    }
    this.current = next;
  }

  /**
   * Updates the current cursor position in-place without creating a jump entry
   * (for example, keeping the exact line/column before leaving the current file).
   */
  syncCurrent(location: EditorNavigationLocation): void {
    if (this.navigating) return;
    const next = normalizeLocation(location);
    if (!this.current || isSameFile(this.current, next)) {
      this.current = next;
    }
  }

  /**
   * Executes a back or forward step using the provided `apply` callback.
   * Rolls back the stacks if `apply` returns false or throws.
   */
  async step(
    direction: "back" | "forward",
    apply: (target: EditorNavigationLocation) => boolean | void | Promise<boolean | void>,
    liveCurrent?: EditorNavigationLocation | null,
  ): Promise<boolean> {
    if (this.navigating) return false;
    const sourceStack = direction === "back" ? this.backStack : this.forwardStack;
    if (sourceStack.length === 0) return false;

    const prevBack = this.backStack.slice();
    const prevForward = this.forwardStack.slice();
    const prevCurrent = this.current ? { ...this.current } : null;

    const anchor = liveCurrent ? normalizeLocation(liveCurrent) : this.current;
    const target = sourceStack[sourceStack.length - 1]!;

    if (direction === "back") {
      this.backStack = this.backStack.slice(0, -1);
      if (anchor && !isSamePoint(anchor, target)) {
        this.forwardStack = [...this.forwardStack, anchor];
      }
    } else {
      this.forwardStack = this.forwardStack.slice(0, -1);
      if (anchor && !isSamePoint(anchor, target)) {
        this.pushBack(anchor);
      }
    }

    this.navigating = true;
    try {
      const ok = await apply({ ...target });
      if (ok === false) {
        this.backStack = prevBack;
        this.forwardStack = prevForward;
        this.current = prevCurrent;
        return false;
      }
      this.current = { ...target };
      return true;
    } catch {
      this.backStack = prevBack;
      this.forwardStack = prevForward;
      this.current = prevCurrent;
      return false;
    } finally {
      this.navigating = false;
    }
  }

  clear(): void {
    this.backStack = [];
    this.forwardStack = [];
    this.current = null;
  }

  private pushBack(entry: EditorNavigationLocation): void {
    const top = this.backStack[this.backStack.length - 1];
    if (top && isSamePoint(top, entry)) return;
    const next = [...this.backStack, entry];
    this.backStack = next.length > this.limit ? next.slice(next.length - this.limit) : next;
  }
}
