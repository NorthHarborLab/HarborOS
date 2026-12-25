import type { DesktopLayout } from "./layout";

export interface DesktopEditSnapshot {
  readonly layout: DesktopLayout;
  readonly pins: string[];
}

export class DesktopEditHistory {
  private undoStack = $state<DesktopEditSnapshot[]>([]);
  private redoStack = $state<DesktopEditSnapshot[]>([]);

  readonly canUndo = $derived(this.undoStack.length > 0);
  readonly canRedo = $derived(this.redoStack.length > 0);

  record(snapshot: DesktopEditSnapshot): void {
    const cloned = structuredClone(snapshot);
    this.undoStack = [...this.undoStack.slice(-29), cloned];
    this.redoStack = [];
  }

  undo(current: DesktopEditSnapshot): DesktopEditSnapshot | null {
    if (this.undoStack.length === 0) {
      return null;
    }
    const previous = this.undoStack[this.undoStack.length - 1]!;
    this.undoStack = this.undoStack.slice(0, -1);
    this.redoStack = [...this.redoStack.slice(-29), structuredClone(current)];
    return structuredClone(previous);
  }

  redo(current: DesktopEditSnapshot): DesktopEditSnapshot | null {
    if (this.redoStack.length === 0) {
      return null;
    }
    const next = this.redoStack[this.redoStack.length - 1]!;
    this.redoStack = this.redoStack.slice(0, -1);
    this.undoStack = [...this.undoStack.slice(-29), structuredClone(current)];
    return structuredClone(next);
  }

  clear(): void {
    this.undoStack = [];
    this.redoStack = [];
  }
}
