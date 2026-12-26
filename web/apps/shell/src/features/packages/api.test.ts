import { readFileSync } from "node:fs";
import { describe, expect, it, vi } from "vitest";
import { packageStoreApi } from "./api";

describe("packageStoreApi", () => {
  it("requests HarborOS /api/system/apps/overview", async () => {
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
      new Response(JSON.stringify({ appId: "harbor-info", activeVersion: "1.0.0" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    await packageStoreApi.rollbackFactory("harbor-info");
    expect(fetchSpy).toHaveBeenCalledWith(
      "/api/system/apps/harbor-info/rollback-factory",
      expect.objectContaining({ method: "POST", body: "{}" }),
    );
    fetchSpy.mockRestore();
  });

  it("renders PackageManagerApp with vertical left-right tablist and tabpanels", () => {
    const source = readFileSync(new URL("./PackageManagerApp.vue", import.meta.url), "utf8");
    expect(source).toContain('role="tablist"');
    expect(source).toContain('aria-orientation="vertical"');
    expect(source).toContain('role="tab"');
    for (const tab of ["installed", "catalog", "sources", "publishers"]) {
      expect(source).toContain(`id="store-panel-${tab}"`);
      expect(source).toContain(`aria-labelledby="store-tab-${tab}"`);
    }
    expect(source).toContain("grid-template-columns: 196px minmax(0, 1fr)");
  });
});
