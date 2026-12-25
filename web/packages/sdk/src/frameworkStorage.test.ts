import type { StorageService } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { bindDesktopFrameworkStorage, desktopFrameworkStorage } from "./frameworkStorage";

function storage(): StorageService {
  return {
    get: vi.fn(),
    set: vi.fn(),
    remove: vi.fn(),
    list: vi.fn(),
    batch: vi.fn(),
    clear: vi.fn(),
    status: vi.fn(),
  } as StorageService;
}

describe("desktop framework storage", () => {
  it("uses the newest live binding and restores the previous one on dispose", () => {
    const first = storage();
    const second = storage();
    const releaseFirst = bindDesktopFrameworkStorage(first);
    const releaseSecond = bindDesktopFrameworkStorage(second);

    expect(desktopFrameworkStorage()).toBe(second);
    releaseSecond();
    expect(desktopFrameworkStorage()).toBe(first);
    releaseSecond();
    releaseFirst();
    expect(desktopFrameworkStorage()).toBeUndefined();
  });

  it("can remove an older binding without disturbing the active client", () => {
    const first = storage();
    const second = storage();
    const releaseFirst = bindDesktopFrameworkStorage(first);
    const releaseSecond = bindDesktopFrameworkStorage(second);

    releaseFirst();
    expect(desktopFrameworkStorage()).toBe(second);
    releaseSecond();
    expect(desktopFrameworkStorage()).toBeUndefined();
  });
});
