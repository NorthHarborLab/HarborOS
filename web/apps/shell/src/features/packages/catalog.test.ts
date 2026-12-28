import { describe, expect, it } from "vitest";
import type { StoreCatalogPackageDto } from "./api";
import { buildCatalog } from "./catalog";

const active = { appId: "harbor-photos", activeVersion: "0.7.5", publisherKeyId: "official" };

function photo(
  version: string,
  patch: Partial<StoreCatalogPackageDto> = {},
): StoreCatalogPackageDto {
  return {
    appId: active.appId,
    name: "Photos",
    packageFileName: `photos-${version}.hpkg`,
    description: "",
    version,
    icon: "harbor:harbor-photos",
    hasBackend: true,
    publisherKeyId: active.publisherKeyId,
    signatureTrusted: true,
    capabilities: [],
    aptDependencies: [],
    installedVersion: null,
    sourceId: "local",
    sourceName: "Local",
    downloadUrl: null,
    sizeBytes: 100,
    sha256: null,
    widgets: [],
    fileHandlers: [],
    ...patch,
  };
}

describe("package catalog", () => {
  it("collapses historical releases without offering a downgrade to an installed app", () => {
    const history = ["0.3.0", "0.7.3", "0.7.1", "0.4.1"].map((version) => photo(version));
    const { entries, updates } = buildCatalog(history, [active]);
    expect(entries).toMatchObject([{ version: "0.7.3", installedVersion: "0.7.5", action: null }]);
    expect(updates.size).toBe(0);
    expect(history).toHaveLength(4);
  });

  it("selects the latest trusted package regardless of input order", () => {
    const releases = [photo("0.7.9"), photo("0.7.10"), photo("1.0.0", { signatureTrusted: false })];
    for (const order of [releases, [...releases].reverse()]) {
      const { entries, updates } = buildCatalog(order, [active]);
      expect(entries).toMatchObject([{ version: "0.7.10", action: "update" }]);
      expect(updates.get(active.appId)).toBe(entries[0]);
    }
  });

  it("keeps sources, publishers and app ids distinct and chooses only a matching trusted update", () => {
    const { entries, updates } = buildCatalog(
      [
        photo("0.7.6"),
        photo("0.7.7", { sourceId: "remote" }),
        photo("0.7.8", { publisherKeyId: "unrelated" }),
        photo("0.7.9", { sourceId: "unsigned", signatureTrusted: false }),
        photo("1.0.0", { appId: "other" }),
      ],
      [active],
    );
    expect(entries).toHaveLength(5);
    expect(entries[2]?.action).toBeNull();
    expect(entries[4]?.action).toBe("install");
    expect(updates.size).toBe(1);
    expect(updates.get(active.appId)?.sourceId).toBe("remote");
  });

  it.each([
    ["1.0.0-rc.10", "1.0.0-rc.2", "update"],
    ["1.0.0", "1.0.0-rc.10", "update"],
    ["1.0.0-alpha", "1.0.0", null],
    ["1.0.0+build.2", "1.0.0+build.1", null],
    ["1.0.0", "1.0.0", "reinstall"],
    ["unknown", "1.0.0", null],
    ["1.0.0", "unknown", null],
  ])("resolves %s against %s", (version, installedVersion, action) => {
    const { entries } = buildCatalog([photo(version, { installedVersion })], []);
    expect(entries[0]?.action).toBe(action);
  });
});
