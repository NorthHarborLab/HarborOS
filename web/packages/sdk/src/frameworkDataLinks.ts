import type { DesktopDataInvalidation, DesktopDataGridRegistration } from "@desktop/contracts";

export interface DesktopFrameworkDataLinks {
  subscribe(listener: (value: DesktopDataInvalidation) => void): () => void;
  registerGrid?(input: DesktopDataGridRegistration, refresh: () => Promise<void>): () => void;
  pendingGrid?(gridId: string, pending: boolean): Promise<void>;
  isBlocked?(): boolean;
  failureRevision?(): number;
  notify?(content: string, type: "warning" | "error"): Promise<void>;
}

const bindings: DesktopFrameworkDataLinks[] = [];

export function bindDesktopFrameworkDataLinks(value: DesktopFrameworkDataLinks): () => void {
  bindings.push(value);
  let active = true;
  return () => {
    if (!active) return;
    active = false;
    const index = bindings.lastIndexOf(value);
    if (index >= 0) bindings.splice(index, 1);
  };
}

export function desktopFrameworkDataLinks(): DesktopFrameworkDataLinks | undefined {
  return bindings.at(-1);
}
