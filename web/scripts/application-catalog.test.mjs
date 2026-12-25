import { test } from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { resolve } from "node:path";
import { discoverApplications, resolveApplication } from "./application-catalog.mjs";

function fixture(t) {
  const root = mkdtempSync(resolve(tmpdir(), "desktop-catalog-test-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  return root;
}
function moduleAt(root, owner, name, overrides = {}) {
  const directory = resolve(
    root,
    owner === "desktop" ? "web/desktop/applications" : `src/services/Harbor.${owner}/management`,
    name,
  );
  mkdirSync(directory, { recursive: true });
  writeFileSync(
    resolve(directory, "package.json"),
    JSON.stringify({ name: overrides.packageName ?? `@fixture/${name}` }),
  );
  writeFileSync(
    resolve(directory, "desktop-package.jsonc"),
    `// Catalog fixture\n${JSON.stringify({
      id: overrides.id ?? name,
      packageName: overrides.packageName ?? `@fixture/${name}`,
      name,
      description: "Fixture module",
      icon: "Box",
      version: "1.0.0",
      entry: "index.html",
      protocolVersion: 1,
      permissions: [],
      defaultSize: { width: 800, height: 600 },
      minSize: { width: 400, height: 300 },
    })}`,
  );
}

test("discovers desktop and service modules in deterministic order with their owner", (t) => {
  const root = fixture(t);
  moduleAt(root, "Secrets", "z-secrets");
  moduleAt(root, "Identity", "a-users");
  moduleAt(root, "desktop", "example");
  mkdirSync(resolve(root, "src/services/Harbor.Identity/management/not-a-module"));
  const apps = discoverApplications(root);
  assert.deepEqual(
    apps.map(({ name, owner }) => ({ name, owner })),
    [
      { name: "a-users", owner: "Identity" },
      { name: "example", owner: "desktop" },
      { name: "z-secrets", owner: "Secrets" },
    ],
  );
  assert.equal(apps[0].path, "src/services/Harbor.Identity/management/a-users");
});
for (const field of ["name", "id", "packageName"]) {
  test(`rejects duplicate module ${field} across different services`, (t) => {
    const root = fixture(t);
    moduleAt(root, "Identity", "users");
    moduleAt(root, "Secrets", field === "name" ? "users" : "settings", {
      id: field === "id" ? "users" : "settings",
      packageName: field === "packageName" ? "@fixture/users" : "@fixture/settings",
    });
    assert.throws(
      () => discoverApplications(root),
      new RegExp(`Duplicate or missing module ${field}`),
    );
  });
}
test("rejects missing module identifiers", (t) => {
  const root = fixture(t);
  moduleAt(root, "Identity", "users", { id: "" });
  assert.throws(() => discoverApplications(root), /缺少 id/);
});
test("resolves a single named module without scanning unrelated broken directories", (t) => {
  const root = fixture(t);
  moduleAt(root, "Secrets", "secret-management");
  const broken = resolve(root, "src/services/Harbor.Identity/management/invalid-module");
  mkdirSync(broken, { recursive: true });
  writeFileSync(resolve(broken, "desktop-package.jsonc"), '{"invalid": true}');
  assert.equal(resolveApplication("secret-management", root).owner, "Secrets");
  assert.throws(() => resolveApplication("missing", root), /Unknown module: missing/);
});
test("discovers all 30 repository desktop applications across 9 services and desktop framework", () => {
  const apps = discoverApplications();
  assert.equal(apps.length, 30);
  const framework = apps.filter((app) => app.owner === "desktop");
  const management = apps.filter((app) => app.owner !== "desktop");
  assert.deepEqual(framework.map((app) => app.name).sort(), ["example", "harbor-info"]);
  assert.equal(management.length, 28);
  assert.deepEqual(
    management
      .filter((app) => app.owner === "Identity")
      .map((app) => app.name)
      .sort(),
    ["permission-management", "personal-center", "user-management"],
  );
  assert.equal(new Set(management.map((app) => app.owner)).size, 9);
  for (const required of [
    "local-files",
    "object-storage",
    "host-monitor",
    "host-services",
    "host-packages",
    "host-firewall",
    "host-ladder",
    "host-terminal",
    "host-docker",
    "host-ports",
    "host-gateway",
    "host-logs",
    "host-backup",
    "dev-workbench",
    "code-studio",
    "db-studio",
    "api-client",
  ]) {
    assert.ok(
      management.some((app) => app.name === required),
      required,
    );
  }
  for (const retired of [
    "permission-catalog",
    "remote-files",
    "identity-security",
    "system-status",
    "session-management",
    "storage-buckets",
    "storage-files",
    "storage-providers",
    "trusted-devices",
  ]) {
    assert.equal(
      apps.some((app) => app.name === retired),
      false,
      retired,
    );
  }
});
