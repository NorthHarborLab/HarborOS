import { readFileSync } from "node:fs";
import { describe, expect, it, vi } from "vitest";
import { packageStoreApi } from "./api";

describe("packageStoreApi", () => {
  it("requests MistyBerry /api/system/apps/overview", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValueOnce(
      new Response(JSON.stringify({ installed: [], catalog: [], publishers: [], sources: [] }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    const data = await packageStoreApi.overview();
    expect(data.installed).toEqual([]);
    expect(fetchSpy).toHaveBeenCalledWith(
      "/api/system/apps/overview",
      expect.objectContaining({ credentials: "same-origin" }),
    );
    fetchSpy.mockRestore();
  });

  it("posts rollback-factory for updated system packages", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValueOnce(
      new Response(JSON.stringify({ appId: "mistyberry-info", activeVersion: "1.0.0" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    await packageStoreApi.rollbackFactory("mistyberry-info");
    expect(fetchSpy).toHaveBeenCalledWith(
      "/api/system/apps/mistyberry-info/rollback-factory",
      expect.objectContaining({ method: "POST", body: "{}" }),
    );
    fetchSpy.mockRestore();
  });

  it("uses the shared sidebar and delayed loading overlay", () => {
    const source = readFileSync(new URL("./PackageManagerApp.vue", import.meta.url), "utf8");
    expect(source).toContain("<AppSidebarLayout");
    expect(source).toContain(':loading="storeLoading.visible.value"');
  });
});
