import { expect, it } from "vitest";
import { buildCatalog, isActiveQueueTaskState, packageChanges } from "./catalog";
import type { StoreCatalogPackageDto } from "./api";

function makeCatalogPkg(overrides: Partial<StoreCatalogPackageDto> = {}): StoreCatalogPackageDto {
  return {
    packageFileName: "demo-1.1.0.mbpkg",
    appId: "demo-app",
    name: "Demo App",
    description: "Demo package",
    version: "1.1.0",
    icon: "mistyberry:mistyberry-devkit",
    hasBackend: false,
    publisherKeyId: "pub-1",
    signatureTrusted: true,
    capabilities: ["secrets.read"],
    aptDependencies: [],
    installedVersion: "1.0.0",
    sourceId: "official",
    sourceName: "Official",
    downloadUrl: "https://repo.example.org/demo-1.1.0.mbpkg",
    sizeBytes: 4096,
    sha256: "abc123",
    widgets: [],
    fileHandlers: [],
    ...overrides,
  };
}

it("only keeps active transfer states visible in the in-page queue", () => {
  expect(isActiveQueueTaskState("queued")).toBe(true);
  expect(isActiveQueueTaskState("downloading")).toBe(true);
  expect(isActiveQueueTaskState("pausing")).toBe(true);
  expect(isActiveQueueTaskState("paused")).toBe(true);
  expect(isActiveQueueTaskState("installing")).toBe(true);
  expect(isActiveQueueTaskState("succeeded")).toBe(false);
  expect(isActiveQueueTaskState("failed")).toBe(false);
});

it("selects recommended updates and preserves denied capabilities on upgrade", () => {
  const pkg = makeCatalogPkg({ capabilities: ["secrets.read", "ai.invoke"] });
  const catalog = buildCatalog([pkg], [
    { appId: "demo-app", activeVersion: "1.0.0", publisherKeyId: "pub-1" },
  ]);
  expect(catalog.updates.get("demo-app")?.version).toBe("1.1.0");
  const diff = packageChanges(pkg, {
    requestedCapabilities: ["secrets.read"],
    grantedCapabilities: [],
    aptDependencies: [],
  });
  expect(diff.added).toEqual(["ai.invoke"]);
  expect(diff.grants).toEqual(["ai.invoke"]);
});
