import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { discoverApplications, resolveApplication } from "./application-catalog.mjs";
import assert from "node:assert/strict";
import test from "node:test";

import { validateManifest } from "./package-app.mjs";
import { parseSourceManifest } from "../packages/module-sdk/src/source-manifest.mjs";

const valid = {
  id: "sample-app",
  packageName: "@mistyberry/sample-app",
  name: "示例",
  description: "示例模块",
  icon: "Box",
  version: "1.2.3",
  entry: "index.html",
  protocolVersion: 1,
  permissions: [],
  defaultSize: { width: 800, height: 600 },
  minSize: { width: 400, height: 300 },
};

test("accepts a catalog-compatible package manifest", () => {
  assert.equal(validateManifest(valid), valid);
  assert.equal(
    validateManifest({ ...valid, icon: "mistyberry:code-studio" }).icon,
    "mistyberry:code-studio",
  );
  assert.equal(validateManifest({ ...valid, icon: "assets/icon.svg" }).icon, "assets/icon.svg");
  assert.throws(() => validateManifest({ ...valid, icon: "../icon.svg" }), /图标/);
  assert.throws(
    () => validateManifest({ ...valid, icon: "https://evil.example/icon.svg" }),
    /图标/,
  );
});

test("source manifests preserve comments while rejecting ambiguous JSONC", () => {
  assert.deepEqual(parseSourceManifest(`// application metadata\n${JSON.stringify(valid)}`), valid);
  assert.throws(
    () => parseSourceManifest(JSON.stringify(valid).replace(/}$/, ",}")),
    /PropertyNameExpected|InvalidSymbol/,
  );
  assert.throws(() => parseSourceManifest(`{"id":"one","id":"two"}`), /DuplicateObjectKey/);
  assert.throws(
    () => parseSourceManifest(JSON.stringify({ ...valid, unexpected: true })),
    /additional properties/,
  );
});

test("rejects deployment URLs and incompatible protocol versions", () => {
  assert.throws(
    () => validateManifest({ ...valid, entryUrl: "https://example.test/" }),
    /entryUrl/,
  );
  assert.throws(() => validateManifest({ ...valid, protocolVersion: 2 }), /协议版本/);
});

test("requires inbox permission and safe window constraints", () => {
  assert.throws(() => validateManifest({ ...valid, notificationScope: "inbox" }), /inbox\/read/);
  assert.throws(
    () => validateManifest({ ...valid, minSize: { width: 900, height: 700 } }),
    /最小窗口尺寸/,
  );
});

test("matches backend version, permission and size boundaries", () => {
  assert.equal(
    validateManifest({ ...valid, version: "1.2.3-rc.1+build.7" }).version,
    "1.2.3-rc.1+build.7",
  );
  for (const version of ["01.2.3", "1.02.3", "1.2.03", "1.2.3-rc.01"])
    assert.throws(() => validateManifest({ ...valid, version }), /SemVer/);
  assert.throws(() => validateManifest({ ...valid, permissions: ["bad"] }), /权限代码/);
  assert.throws(
    () => validateManifest({ ...valid, defaultSize: { width: 239, height: 600 } }),
    /窗口尺寸/,
  );
});

test("requires an explicit user management capability and read entry permission", () => {
  assert.throws(() => validateManifest({ ...valid, userManagement: "true" }), /userManagement/);
  assert.throws(() => validateManifest({ ...valid, userManagement: true }), /identity.person/);
  assert.equal(
    validateManifest({ ...valid, userManagement: true, permissions: ["identity.person/read"] })
      .userManagement,
    true,
  );
});

test("requires an explicit permission management capability and role read permission", () => {
  assert.throws(
    () => validateManifest({ ...valid, permissionManagement: "true" }),
    /permissionManagement/,
  );
  assert.throws(() => validateManifest({ ...valid, permissionManagement: true }), /identity.role/);
  assert.equal(
    validateManifest({ ...valid, permissionManagement: true, permissions: ["identity.role/read"] })
      .permissionManagement,
    true,
  );
});

test("host capabilities require their read permissions", () => {
  assert.throws(() => validateManifest({ ...valid, hostServices: "true" }), /hostServices/);
  assert.throws(() => validateManifest({ ...valid, hostServices: true }), /host.service\/read/);
  assert.equal(
    validateManifest({
      ...valid,
      hostServices: true,
      permissions: ["host.service/read"],
    }).hostServices,
    true,
  );
  for (const [capability, requiredPermission] of [
    ["hostPackages", "host.package/read"],
    ["hostFirewall", "host.firewall/read"],
    ["hostTerminal", "host.terminal/read"],
    ["hostDocker", "host.docker/read"],
    ["hostMonitor", "host.monitor/read"],
    ["hostPorts", "host.ports/read"],
    ["hostGateway", "host.gateway/read"],
    ["hostLogs", "host.logs/read"],
    ["hostBackup", "host.backup/read"],
    ["devWorkbench", "dev.project/read"],
    ["devEditor", "dev.editor/read"],
    ["devDatabase", "dev.database/read"],
    ["devApiClient", "dev.api/read"],
    ["hostSftp", "host.sftp/read"],
  ]) {
    assert.throws(
      () => validateManifest({ ...valid, [capability]: "true" }),
      new RegExp(capability),
    );
    assert.throws(
      () => validateManifest({ ...valid, [capability]: true }),
      new RegExp(requiredPermission.replace("/", "\\/")),
    );
    const accepted = parseSourceManifest(
      JSON.stringify({
        ...valid,
        [capability]: true,
        permissions: [requiredPermission],
      }),
    );
    assert.equal(accepted[capability], true);
  }
});

test("only the project workbench may declare optional editor access", () => {
  const combined = {
    ...valid,
    id: "dev-workbench",
    devEditor: true,
    devWorkbench: true,
    permissions: ["dev.project/read"],
    optionalPermissions: ["dev.editor/read"],
  };
  assert.equal(parseSourceManifest(JSON.stringify(combined)).devEditor, true);
  for (const change of [
    { id: "code-studio" },
    { devWorkbench: false },
    { optionalPermissions: ["dev.editor/write"] },
    { permissions: [] },
  ]) {
    assert.throws(
      () => validateManifest({ ...combined, ...change }),
      /读取权限|dev\.(editor|project)\/read/,
    );
  }
});
test("remote files packages may combine hostSftp with local-files storage management", () => {
  const combined = {
    ...valid,
    hostSftp: true,
    storageManagement: "local-files",
    permissions: ["host.sftp/read", "storage.local-file/read"],
    optionalPermissions: ["host.sftp/write", "host.sftp/transfer", "storage.local-file/create"],
  };
  assert.deepEqual(parseSourceManifest(JSON.stringify(combined)), combined);
  assert.throws(
    () => validateManifest({ ...combined, permissions: ["host.sftp/read"] }),
    /storage\.local-file\/read/,
  );
  assert.throws(
    () => validateManifest({ ...combined, permissions: ["storage.local-file/read"] }),
    /host\.sftp\/read/,
  );
});

test("host-terminal may declare hostSftp with optional host.sftp/read permission", () => {
  const combined = {
    ...valid,
    id: "host-terminal",
    hostTerminal: true,
    hostSftp: true,
    permissions: ["host.terminal/read"],
    optionalPermissions: ["host.terminal/connect", "host.sftp/read", "storage.local-file/read"],
  };
  assert.deepEqual(parseSourceManifest(JSON.stringify(combined)), combined);
  assert.throws(() => validateManifest({ ...combined, id: "other-app" }), /host\.sftp\/read/);
  assert.throws(() => validateManifest({ ...combined, hostTerminal: false }), /host\.sftp\/read/);
  assert.throws(
    () => validateManifest({ ...combined, optionalPermissions: ["host.sftp/write"] }),
    /host\.sftp\/read/,
  );
});

test("unified audit capability supports single and combined entry modes", () => {
  assert.equal(
    validateManifest({
      ...valid,
      auditManagement: "person",
      permissions: ["audit.event/read"],
    }).auditManagement,
    "person",
  );
  assert.throws(
    () =>
      validateManifest({
        ...valid,
        auditManagement: "person",
        permissions: ["audit.system/read"],
      }),
    /读取|read/,
  );
  assert.equal(
    validateManifest({
      ...valid,
      auditManagement: "person",
      permissionMode: "any",
      permissions: ["audit.event/read", "audit.system/read", "audit.settings/read"],
    }).permissionMode,
    "any",
  );
  assert.throws(
    () =>
      validateManifest({ ...valid, auditManagement: "system", permissions: ["audit.system/read"] }),
    /auditManagement/,
  );
});

test("only security remains an identity administration capability", () => {
  assert.equal(
    validateManifest({
      ...valid,
      identityAdministration: "security",
      permissions: ["identity.security/read"],
    }).identityAdministration,
    "security",
  );
  assert.throws(
    () =>
      validateManifest({
        ...valid,
        identityAdministration: "security",
        permissions: ["identity.session/read"],
      }),
    /read/,
  );
  for (const [kind, resource] of [
    ["sessions", "identity.session"],
    ["devices", "identity.device"],
    ["accounts", "identity.person"],
  ]) {
    assert.throws(
      () =>
        validateManifest({
          ...valid,
          identityAdministration: kind,
          permissions: [resource + "/read"],
        }),
      /identityAdministration/,
    );
  }
});

test("unified notification channels capability supports single and combined entry modes", () => {
  assert.equal(
    validateManifest({
      ...valid,
      notificationManagement: "channels",
      permissions: ["notification.channel/read"],
    }).notificationManagement,
    "channels",
  );
  assert.throws(
    () =>
      validateManifest({
        ...valid,
        notificationManagement: "channels",
        permissions: ["notification.business/read"],
      }),
    /读取|read/,
  );
  assert.equal(
    validateManifest({
      ...valid,
      notificationManagement: "channels",
      permissionMode: "any",
      permissions: ["notification.channel/read"],
    }).permissionMode,
    "any",
  );
  for (const retired of ["businesses", "deliveries", "inbox"]) {
    assert.throws(
      () =>
        validateManifest({
          ...valid,
          notificationManagement: retired,
          permissions: ["notification.channel/read"],
        }),
      /notificationManagement/,
    );
  }
});

test("storage capabilities require their isolated read permissions", () => {
  for (const [kind, resource, other] of [
    ["local-files", "storage.local-file", "storage.bucket"],
    ["object-storage", "storage.bucket", "storage.local-file"],
  ]) {
    assert.equal(
      validateManifest({ ...valid, storageManagement: kind, permissions: [`${resource}/read`] })
        .storageManagement,
      kind,
    );
    assert.throws(
      () =>
        validateManifest({
          ...valid,
          storageManagement: kind,
          permissions: [`${other}/read`, `${resource}/edit`],
        }),
      /读取|read/,
    );
  }
  assert.equal(
    validateManifest({
      ...valid,
      storageManagement: "object-storage",
      permissionMode: "any",
      permissions: ["storage.bucket/read", "storage.provider/read"],
    }).storageManagement,
    "object-storage",
  );
  assert.equal(
    validateManifest({
      ...valid,
      bucketStorage: "app-dir",
      permissions: ["storage.file/read"],
    }).bucketStorage,
    "app-dir",
  );
  for (const obsolete of ["files", "buckets", "providers", "profiles", "routes"]) {
    assert.throws(
      () => validateManifest({ ...valid, storageManagement: obsolete }),
      /storageManagement/,
    );
  }
});

test("MistyBerry Info combines status with optional security access and replaces both old packages", () => {
  const app = validateManifest({
    id: "mistyberry-info",
    packageName: "@mistyberry/mistyberry-info",
    name: "MistyBerry Info",
    description: "System status and security",
    icon: "mistyberry:mistyberry-info",
    version: "1.0.0",
    entry: "index.html",
    protocolVersion: 1,
    menuId: "identity.security",
    systemStatus: true,
    identityAdministration: "security",
    permissions: [],
    optionalPermissions: ["identity.security/read", "identity.security/edit"],
    defaultSize: { width: 1060, height: 680 },
    minSize: { width: 720, height: 500 },
  });
  assert.equal(app.id, "mistyberry-info");
  assert.equal(app.menuId, "identity.security");
  assert.equal(app.systemStatus, true);
  assert.equal(app.identityAdministration, "security");
  assert.deepEqual(app.permissions, []);
  assert.deepEqual(app.optionalPermissions, ["identity.security/read", "identity.security/edit"]);
  for (const change of [
    { id: "other-app" },
    { systemStatus: false },
    { optionalPermissions: ["identity.security/edit"] },
  ]) {
    assert.throws(() => validateManifest({ ...app, ...change }), /identity\.security\/read/);
  }
  for (const id of [
    "identity-security",
    "permission-catalog",
    "system-status",
    "session-management",
    "trusted-devices",
  ]) {
    assert.throws(() => validateManifest({ ...valid, id, packageName: `@mistyberry/${id}` }), /下线/);
  }
});

test("all active applications carry valid independent package and version declarations", () => {
  const applications = discoverApplications();
  assert.equal(applications.length, 22);
  for (const name of ["host-gateway", "host-logs", "host-backup"]) {
    assert.equal(resolveApplication(name).owner, "system");
  }
  for (const application of applications) {
    const resolved = resolveApplication(application.name);
    const source = parseSourceManifest(
      readFileSync(resolve(resolved.directory, "desktop-package.jsonc"), "utf8"),
      resolve(resolved.directory, "desktop-package.jsonc"),
    );
    assert.deepEqual(validateManifest(source), source);
    const pkg = JSON.parse(readFileSync(resolve(resolved.directory, "package.json"), "utf8"));
    assert.equal(source.version, pkg.version);
    assert.equal(source.protocolVersion, 1);
  }
});

test("combined entry mode cannot be used to broaden unrelated business capability access", () => {
  const allowedAudit = {
    ...valid,
    auditManagement: "person",
    permissionMode: "any",
    permissions: ["audit.event/read", "audit.system/read", "audit.settings/read"],
  };
  assert.equal(validateManifest(allowedAudit), allowedAudit);
  assert.throws(() =>
    validateManifest({
      ...allowedAudit,
      permissions: ["audit.event/read", "desktop.package/read"],
    }),
  );

  const allowedNotification = {
    ...valid,
    notificationManagement: "channels",
    permissionMode: "any",
    permissions: ["notification.channel/read"],
  };
  assert.equal(validateManifest(allowedNotification), allowedNotification);
  assert.throws(
    () =>
      validateManifest({
        ...allowedNotification,
        permissions: ["notification.channel/read", "notification.business/read"],
      }),
    /组合入口/,
  );
  assert.throws(
    () =>
      validateManifest({
        ...allowedNotification,
        permissions: [...allowedNotification.permissions, "desktop.package/install"],
      }),
    /组合入口/,
  );

  assert.throws(() => validateManifest({ ...valid, permissionMode: "any" }));
  assert.throws(() => validateManifest({ ...allowedAudit, permissionMode: "whatever" }));
  assert.throws(() => validateManifest({ ...valid, selfService: "true" }));
  assert.throws(() => validateManifest({ ...valid, systemStatus: "true" }));
});

test("validates widget bounds, unique IDs and popover dimensions", () => {
  const widget = {
    id: "resource",
    name: "资源",
    icon: "Monitor",
    minSize: { columns: 2, rows: 2 },
    defaultSize: { columns: 3, rows: 2 },
    maxSize: { columns: 6, rows: 4 },
    popover: { width: 420, height: 460 },
  };
  const pkg = {
    ...valid,
    widgets: [
      widget,
      { ...widget, id: "bubble", contentOnly: true, snapToGrid: false },
      { ...widget, id: "fixed", snapToGrid: true },
    ],
  };
  assert.deepEqual(validateManifest(parseSourceManifest(JSON.stringify(pkg))), pkg);
  assert.throws(() =>
    parseSourceManifest(
      JSON.stringify({ ...valid, widgets: [{ ...widget, contentOnly: "true" }] }),
    ),
  );
  assert.throws(() =>
    parseSourceManifest(
      JSON.stringify({ ...valid, widgets: [{ ...widget, snapToGrid: "false" }] }),
    ),
  );
  for (const widgets of [
    [{ ...widget, contentOnly: "false" }],
    [{ ...widget, snapToGrid: 0 }],
    [{ ...widget, snapToGrid: null }],
    [widget, widget],
    [{ ...widget, minSize: { columns: 4, rows: 2 } }],
    [{ ...widget, maxSize: { columns: 6, rows: 1 } }],
    [{ ...widget, popover: { width: 5000, height: 460 } }],
  ])
    assert.throws(() => validateManifest({ ...valid, widgets }), /小组件/);
});

test("role permissions require both capabilities and restrict the any-mode entry", () => {
  const app = {
    ...valid,
    id: "permission-management",
    permissionManagement: true,
    foundationManagement: "permissions",
    permissionMode: "any",
    permissions: ["identity.role/read", "identity.permission/read"],
  };
  assert.equal(validateManifest(app), app);
  for (const change of [
    { permissionManagement: false },
    { foundationManagement: undefined },
    { permissions: ["identity.role/read"] },
    { permissions: [...app.permissions, "identity.permission/edit"] },
  ])
    assert.throws(() => validateManifest({ ...app, ...change }));
});
