import { kernelApi, type DesktopStorageEntryDto } from "./api";

class DesktopPersonalStorage {
  private entries = $state<Record<string, string>>({});
  loaded = $state(false);

  private composeKey(appId: string, key: string): string {
    return `${appId}::${key}`;
  }

  hydrate(rows: readonly DesktopStorageEntryDto[]): void {
    const map: Record<string, string> = {};
    for (const row of rows) {
      map[this.composeKey(row.appId, row.key)] = row.valueJson;
    }
    this.entries = map;
    this.loaded = true;
  }

  clear(): void {
    this.entries = {};
    this.loaded = false;
  }

  readJson<T>(appId: string, key: string, fallback: T): T {
    const raw = this.entries[this.composeKey(appId, key)];
    if (!raw) {
      return fallback;
    }
    try {
      return JSON.parse(raw) as T;
    } catch {
      return fallback;
    }
  }

  async writeJson(appId: string, key: string, value: unknown | null): Promise<void> {
    const composite = this.composeKey(appId, key);
    const serialized = value === null ? null : JSON.stringify(value);
    if (serialized === null) {
      const copy = { ...this.entries };
      delete copy[composite];
      this.entries = copy;
    } else {
      this.entries = { ...this.entries, [composite]: serialized };
    }
    await kernelApi.mutateStorage([{ appId, key, valueJson: serialized }]);
  }
}

export const desktopStorage = new DesktopPersonalStorage();
