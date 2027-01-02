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
    owner === "desktop" ? "web/applications" : "web/system-apps",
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
  mkdirSync(resolve(root, "web/system-apps/not-a-module"));
  const apps = discoverApplications(root);
  assert.deepEqual(
    apps.map(({ name, owner }) => ({ name, owner })),
    [
      { name: "a-users", owner: "system" },
      { name: "example", owner: "desktop" },
      { name: "z-secrets", owner: "system" },
    ],
  );
  assert.equal(apps[0].path, "web/system-apps/a-users");
});
for (const field of ["name", "id", "packageName"]) {
  test(`rejects duplicate module ${field} across different services`, (t) => {
    const root = fixture(t);
    moduleAt(root, "desktop", "users");
    moduleAt(root, "system", field === "name" ? "users" : "settings", {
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
  moduleAt(root, "system", "users", { id: "" });
  assert.throws(() => discoverApplications(root), /缺少 id/);
});
test("resolves a single named module without scanning unrelated broken directories", (t) => {
  const root = fixture(t);
  moduleAt(root, "system", "secret-management");
  const broken = resolve(root, "web/system-apps/invalid-module");
  mkdirSync(broken, { recursive: true });
  writeFileSync(resolve(broken, "desktop-package.jsonc"), '{"invalid": true}');
  assert.equal(resolveApplication("secret-management", root).owner, "system");
  assert.throws(() => resolveApplication("missing", root), /Unknown module: missing/);
});
test("discovers all 22 repository MistyBerry applications across desktop framework and system apps", () => {
  const apps = discoverApplications();
  assert.equal(apps.length, 22);
  const framework = apps.filter((app) => app.owner === "desktop");
  const system = apps.filter((app) => app.owner === "system");
  assert.deepEqual(
    framework.map((app) => app.name),
    ["example"],
  );
  assert.equal(system.length, 21);
  for (const required of [
    "local-files",
    "object-storage",
    "host-monitor",
    "host-services",
    "host-packages",
    "host-firewall",
    "host-terminal",
    "host-disks",
    "host-ports",
    "host-gateway",
    "host-logs",
    "host-backup",
    "user-management",
    "secret-management",
    "system-audit",
    "task-management",
    "notification-center",
    "notification-channels",
    "ai-settings",
    "ai-playground",
    "ai-invocations",
  ]) {
    assert.ok(
      system.some((app) => app.name === required),
      required,
    );
  }
  for (const retired of [
    "personal-center",
    "mistyberry-info",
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
