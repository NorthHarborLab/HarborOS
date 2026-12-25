import { describe, expect, it, vi } from "vitest";
import { desktopEnumEntry, loadDesktopEnumDictionary } from "./enumDictionary";

describe("enum dictionary", () => {
  it("caches dictionaries and resolves entries", async () => {
    const get = vi.fn(async () => ({
      key: "enum.gateway-state",
      name: "网关状态",
      version: "1",
      items: [{ value: "ready", label: "就绪", color: "success" as const }],
    }));
    const service = { get };
    const first = await loadDesktopEnumDictionary("enum.gateway-state", service);
    const second = await loadDesktopEnumDictionary("enum.gateway-state", service);
    expect(first).toBe(second);
    expect(get).toHaveBeenCalledOnce();
    expect(desktopEnumEntry(first, "ready")?.label).toBe("就绪");
  });
});
