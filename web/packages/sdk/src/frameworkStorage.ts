import type { StorageService } from "@desktop/contracts";

const bindings: StorageService[] = [];

/** Registers the current module storage for SDK-owned framework capabilities. */
export function bindDesktopFrameworkStorage(storage: StorageService): () => void {
  bindings.push(storage);
  let active = true;
  return () => {
    if (!active) return;
    active = false;
    const index = bindings.lastIndexOf(storage);
    if (index >= 0) bindings.splice(index, 1);
  };
}

/** Returns the storage owned by the most recently created live desktop client. */
export function desktopFrameworkStorage(): StorageService | undefined {
  return bindings.at(-1);
}
