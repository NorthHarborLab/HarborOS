import { describe, expect, it } from "vitest";
import type { StoreCatalogPackageDto } from "./api";
import { buildCatalog, parsePreferences, packageChanges, indexStatus } from "./catalog";

const active = { appId: "mistyberry-photos", activeVersion: "0.7.5", publisherKeyId: "official" };

function photo(
  version: string,
  patch: Partial<StoreCatalogPackageDto> = {},
): StoreCatalogPackageDto {
  return {
    appId: active.appId,
    name: "Photos",
    packageFileName: `photos-${version}.mbpkg`,
    description: "",
    version,
    icon: "mistyberry:mistyberry-photos",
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
    const { entries } = buildCatalog(
      [photo(version, { installedVersion })],
      [],
      parsePreferences({ includeTesting: true }),
    );
    expect(entries[0]?.action).toBe(action);
  });
});

describe("administrator selection and approval", () => {
  const releases = [
    photo("0.7.6"),
    photo("0.6.0"),
    photo("0.7.9", { sourceId: "remote" }),
    photo("1.0.0-beta.2"),
    photo("2.0.0", { publisherKeyId: "third-party" }),
  ];
  it("prioritizes a selected source, then falls back to another trusted update", () => {
    const prefs = parsePreferences({ sourceOrder: ["local", "remote"] });
    const catalog = buildCatalog(releases, [active], prefs);
    expect(catalog.updates.get(active.appId)).toMatchObject({ version: "0.7.6", priority: 1 });
    expect(catalog.entries).toHaveLength(3);
    expect(catalog.history(active.appId).find((pkg) => pkg.version === "0.6.0")?.action).toBe(
      "downgrade",
    );
    expect(catalog.history(active.appId).find((pkg) => pkg.version === "2.0.0")?.blocked).toBe(
      "publisherMismatch",
    );
    const fallback = buildCatalog(releases, [active], prefs, new Set(["local"]));
    expect(fallback.updates.get(active.appId)?.version).toBe("0.7.9");
    expect(fallback.history(active.appId).find((pkg) => pkg.version === "0.6.0")?.blocked).toBe(
      "indexBlocked",
    );
    expect(
      buildCatalog(releases, [active], parsePreferences({ includeTesting: true })).updates.get(
        active.appId,
      )?.version,
    ).toBe("1.0.0-beta.2");
  });
  it("a lock also covers testing releases and historical rollback", () => {
    const result = buildCatalog(
      releases,
      [active],
      parsePreferences({ includeTesting: true, locked: [active.appId] }),
    );
    expect(result.updates.size).toBe(0);
    expect(result.history(active.appId).every((pkg) => pkg.action === null)).toBe(true);
  });
  it("does not inherit a publisher trust decision across expired or revoked index keys", () => {
    const src = {
      isBuiltin: false,
      indexVerified: true,
      indexKeyId: "key",
      indexExpiresAtMs: 1234,
    };
    expect(indexStatus(src, [{ keyId: "key" }], 1233)).toBe("signedIndex");
    expect(indexStatus(src, [{ keyId: "key" }], 1234)).toBe("expiredIndex");
    expect(indexStatus(src, [], 1200)).toBe("indexBlocked");
    expect(indexStatus({ ...src, indexKeyId: null }, [], 1200)).toBe("unsignedIndex");
  });
  it("preserves denied capabilities and reports new, removed and changed dependencies", () => {
    const library = { installed: true, satisfied: true, package: "library", minVersion: "1.0" };
    const changes = packageChanges(
      {
        capabilities: ["new", "existing", "denied"],
        aptDependencies: [
          { ...library, minVersion: "2.0", satisfied: false },
          { ...library, package: "added" },
        ],
      },
      {
        requestedCapabilities: ["existing", "removed", "denied"],
        grantedCapabilities: ["existing"],
        aptDependencies: [library, { ...library, package: "removed" }],
      },
    );
    expect(changes.added).toEqual(["new"]);
    expect(changes.removed).toEqual(["removed"]);
    expect(changes.grants).toEqual(["new", "existing"]);
    expect(changes.dependencies).toMatchObject([
      { name: "library", before: { minVersion: "1.0" }, after: { minVersion: "2.0" } },
      { name: "removed", after: undefined },
      { name: "added", before: undefined },
    ]);
  });
});
