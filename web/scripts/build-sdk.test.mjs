import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { execFileSync } from "node:child_process";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import test from "node:test";
import { sdkRoot, workspaceRoot, verifySdkArchiveInputs } from "./build-sdk.mjs";

test("SDK distribution contains only closed imports and declared public dependencies", async () => {
  assert.ok((await verifySdkArchiveInputs()) > 100);
  const sdk = await import(pathToFileURL(resolve(sdkRoot, "dist/index.js")));
  assert.ok(sdk.DatePicker);
  assert.ok(sdk.DateRangePicker);
  for (const componentName of [
    "AppSidebarLayout",
    "AppTopTabsLayout",
    "AppSplitPaneLayout",
    "AppSinglePageLayout",
    "AppContextBar",
    "AppPageTransition",
    "AppLoadingOverlay",
    "AppLoadingState",
    "SquareSwitch",
    "SearchBox",
    "EmptyState",
    "AppIcon",
    "FormModal",
    "EnumTag",
    "CopyButton",
    "FeedbackToast",
    "MotionTransition",
  ]) {
    assert.ok(sdk[componentName], `Missing root SDK component export: ${componentName}`);
  }
  for (const fnName of [
    "createAppClient",
    "MistyBerryBackendError",
    "isMistyBerryBackendError",
    "useMistyBerryDesktop",
    "useWindowIntent",
    "useDesktopStorage",
    "useAppFeedback",
    "useAppLayout",
    "useAppLoading",
    "useDesktopFormatters",
    "prefersReducedMotion",
    "bindModuleTheme",
  ]) {
    assert.equal(typeof sdk[fnName], "function", `Missing root SDK function export: ${fnName}`);
  }
  const layoutModule = await import(
    pathToFileURL(resolve(sdkRoot, "dist/internal/ui/layout/index.js"))
  );
  assert.equal(typeof layoutModule.useAppLayout, "function");
  assert.ok(layoutModule.AppSidebarLayout);
  assert.ok(layoutModule.AppTopTabsLayout);
  assert.ok(layoutModule.AppSplitPaneLayout);
  assert.ok(layoutModule.AppSinglePageLayout);
  assert.ok(layoutModule.AppContextBar);
  assert.equal(typeof sdk.createDesktopClient, "function");
  for (const name of ["Gateway", "Logs", "Backup"]) {
    assert.equal(typeof sdk["createHost" + name + "Client"], "function");
    assert.equal(typeof sdk["dispatchHost" + name], "function");
  }
  assert.equal(typeof sdk.encodeDesktopBootstrap, "function");
  assert.equal(typeof sdk.encodeAppIntent, "function");
  assert.equal(typeof sdk.parseAppIntent, "function");
  assert.equal(typeof sdk.openAppIntent, "function");
  assert.equal(typeof sdk.formatUtcToDesktopDateTime, "function");
  assert.equal(typeof sdk.parseUtcDate, "function");
  assert.equal(typeof sdk.formatUtcToDatetimeLocal, "function");
  assert.equal(typeof sdk.parseDatetimeLocalToUtcIso, "function");
  assert.equal(typeof sdk.validateCronExpression, "function");
  assert.equal(typeof sdk.describeCronExpression, "function");
  assert.equal(typeof sdk.getNextCronOccurrences, "function");
  assert.equal(typeof sdk.formatBytes, "function");
  assert.equal(typeof sdk.formatCountdownMmSs, "function");
  assert.equal(typeof sdk.copyTextToClipboard, "function");
  const contracts = await import(
    pathToFileURL(resolve(sdkRoot, "dist/internal/contracts/index.js"))
  );
  assert.equal(typeof contracts.encodeAppIntent, "function");
  assert.equal(typeof contracts.parseAppIntent, "function");
  assert.equal(sdk.startDesktopPreview, undefined);
  const manifest = JSON.parse(await readFile(resolve(sdkRoot, "package.json"), "utf8"));
  assert.equal(manifest.name, "@mistyberry/desktop-sdk");
  assert.ok(!JSON.stringify(manifest).includes("workspace:"));
});

test("SDK archives reproduce identical bytes and include an executable standalone packager", async () => {
  const directory = await mkdtemp(resolve(tmpdir(), "desktop-sdk-reproducible-"));
  try {
    const paths = [resolve(directory, "first.tgz"), resolve(directory, "second.tgz")];
    for (const path of paths)
      execFileSync("python3", [
        resolve(workspaceRoot, "scripts/build-sdk-archive.py"),
        sdkRoot,
        path,
      ]);
    const hashes = await Promise.all(
      paths.map(async (path) =>
        createHash("sha256")
          .update(await readFile(path))
          .digest("hex"),
      ),
    );
    assert.equal(hashes[0], hashes[1]);
    const report = JSON.parse(
      execFileSync(
        "python3",
        [
          "-c",
          "import json,sys,tarfile; t=tarfile.open(sys.argv[1]); p=json.load(t.extractfile('package/package.json')); print(json.dumps({'mode': t.getmember('package/dist/packager.mjs').mode, 'scripts': 'scripts' in p, 'files': t.getnames()}))",
          paths[0],
        ],
        { encoding: "utf8" },
      ),
    );
    assert.equal(report.mode, 0o755);
    assert.equal(report.scripts, false);
    assert.ok(report.files.includes("package/dist/tools/package-app.py"));
    assert.ok(report.files.includes("package/dist/internal/ui/FormModal.vue.d.ts"));
    assert.ok(report.files.includes("package/dist/internal/ui/CronExpressionInput.vue.d.ts"));
    assert.ok(report.files.includes("package/dist/internal/ui/TimeZoneSelect.vue.d.ts"));
    assert.ok(report.files.includes("package/dist/internal/ui/CopyButton.vue.d.ts"));
    for (const name of ["DatePicker", "DateRangePicker", "CalendarInput"]) {
      assert.ok(report.files.includes(`package/dist/internal/ui/${name}.vue`));
      assert.ok(report.files.includes(`package/dist/internal/ui/${name}.vue.d.ts`));
    }
    assert.ok(report.files.includes("package/dist/internal/ui/calendarPicker.css"));
    assert.ok(report.files.every((file) => !file.includes(".test.") && !file.includes("/src/")));
  } finally {
    await rm(directory, { recursive: true, force: true });
  }
});

test("published packager builds only its current standalone module", async () => {
  const directory = await mkdtemp(resolve(tmpdir(), "desktop-sdk-package-"));
  try {
    const manifest = {
      id: "isolated-fixture",
      packageName: "@fixture/isolated",
      name: "独立模块",
      description: "SDK package verification",
      icon: "Box",
      version: "1.2.3",
      entry: "index.html",
      protocolVersion: 1,
      permissions: [],
      defaultSize: { width: 800, height: 600 },
      minSize: { width: 400, height: 300 },
    };
    await writeFile(
      resolve(directory, "desktop-package.jsonc"),
      `// Standalone source manifest\n${JSON.stringify(manifest)}`,
    );
    await writeFile(
      resolve(directory, "package.json"),
      JSON.stringify({
        name: "@fixture/isolated",
        version: "1.2.3",
        packageManager: "pnpm@10.26.0",
        scripts: { build: "node build.mjs" },
      }),
    );
    await writeFile(
      resolve(directory, "build.mjs"),
      'import {mkdirSync,writeFileSync} from "node:fs"; mkdirSync(process.env.APP_OUT_DIR,{recursive:true}); writeFileSync(`${process.env.APP_OUT_DIR}/index.html`,"<p>standalone</p>");',
    );
    const output = resolve(directory, "package.zip");
    execFileSync(process.execPath, [resolve(sdkRoot, "dist/packager.mjs"), "--output", output], {
      cwd: directory,
      stdio: "pipe",
    });
    const files = JSON.parse(
      execFileSync(
        "python3",
        [
          "-c",
          "import json,sys,zipfile; z=zipfile.ZipFile(sys.argv[1]); print(json.dumps(z.namelist()))",
          output,
        ],
        { encoding: "utf8" },
      ),
    );
    assert.deepEqual(files.sort(), ["desktop-package.json", "index.html"]);
  } finally {
    await rm(directory, { recursive: true, force: true });
  }
});

test("preview is explicit, permission-restricted, isolated and disposable", async () => {
  const { startDesktopPreview } = await import(pathToFileURL(resolve(sdkRoot, "dist/devtools.js")));
  const { createDesktopClient } = await import(pathToFileURL(resolve(sdkRoot, "dist/index.js")));
  assert.throws(
    () => startDesktopPreview({ enabled: false, appId: "preview-test" }),
    /explicitly enabled/,
  );
  const keys = ["window", "location", "history", "document"];
  const originals = new Map(
    keys.map((key) => [key, Object.getOwnPropertyDescriptor(globalThis, key)]),
  );
  const events = new EventTarget();
  const location = new URL("http://localhost:5600/#existing=value");
  let banner;
  const window = {
    addEventListener: events.addEventListener.bind(events),
    removeEventListener: events.removeEventListener.bind(events),
    setTimeout,
    postMessage(data) {
      queueMicrotask(() => {
        const event = new Event("message");
        Object.assign(event, { data, source: window, origin: location.origin });
        events.dispatchEvent(event);
      });
    },
  };
  window.parent = window;
  const environment = {
    window,
    location,
    history: {
      state: { router: "preserved" },
      replaceState(state, _title, url) {
        this.state = structuredClone(state);
        location.href = new URL(url, location).href;
      },
    },
    document: {
      querySelector: () => banner,
      createElement: () => ({
        dataset: {},
        style: {},
        setAttribute() {},
        remove() {
          banner = undefined;
        },
      }),
      body: {
        append(element) {
          banner = element;
        },
      },
    },
  };
  for (const [key, value] of Object.entries(environment))
    Object.defineProperty(globalThis, key, { value, configurable: true });
  let host, client;
  try {
    host = startDesktopPreview({
      enabled: true,
      appId: "preview-test",
      appName: "预览测试",
      permissions: ["identity.person/read"],
      handlers: { "users.list": () => ({ items: [], total: 0 }) },
    });
    client = createDesktopClient({ timeoutMs: 100 });
    assert.equal((await client.ready()).environmentId, "local-preview");
    assert.equal(host.context.accentColor, "#0067C0");
    assert.equal((await client.theme.get()).accentColor, "#0067C0");
    await client.clipboard.writeText("preview-copy");
    assert.equal(await client.clipboard.readText(), "preview-copy");
    assert.equal(await client.dialogs.openFile(), null);
    assert.deepEqual(await client.dialogs.openFiles(), []);
    assert.equal((await client.notifications.list()).items.length, 0);
    await client.tip.success("Saved in preview");
    assert.equal(await client.message.question("Confirm in preview?"), true);
    assert.equal((await client.appBackend.request({ path: "/ping" })).status, 200);
    host.setTheme({ mode: "dark", accentColor: "#7C3AED" });
    assert.equal((await client.theme.get()).mode, "dark");
    host.setLocale("en-US");
    assert.equal(await client.locale.get(), "en-US");
    host.setMode("widget");
    assert.equal(host.context.mode, "widget");
    assert.equal(await client.permissions.can("identity.person/read"), true);
    assert.equal(await client.permissions.can("identity.person/delete"), false);
    assert.equal((await client.profile.get()).username, "preview");
    await client.storage.set("note", { text: "local" });
    assert.deepEqual((await client.storage.get("note")).value, { text: "local" });
    await assert.rejects(client.profile.update("changed"), { code: "PREVIEW_NOT_CONFIGURED" });
    assert.throws(
      () => startDesktopPreview({ enabled: true, appId: "duplicate" }),
      /already running/,
    );
    assert.match(banner.textContent, /未连接后台/);
    host.dispose();
    assert.equal(location.hash, "#existing=value");
    assert.equal(banner, undefined);
    await assert.rejects(client.permissions.can("identity.person/read"), /timed out/i);
    assert.deepEqual(history.state, { router: "preserved" });
    client.destroy();
    // HMR cleanup restores the URL and permits a new host in the same document.
    host = startDesktopPreview({ enabled: true, appId: "preview-test" });
    client = createDesktopClient({ timeoutMs: 100 });
    assert.equal((await client.ready()).appId, "preview-test");
    const previousSession = host.context.sessionId;
    const previewHash = location.hash;
    events.dispatchEvent(new Event("pagehide"));
    assert.equal(banner, undefined);
    assert.equal(location.hash, previewHash);
    assert.ok(history.state.__mistyberryDesktopPreview);
    // A changed bootstrap must never be taken over using a stale preview marker.
    location.hash = "#desktop=real-host-bootstrap";
    assert.throws(
      () => startDesktopPreview({ enabled: true, appId: "preview-test" }),
      /existing desktop bootstrap/,
    );
    location.hash = previewHash;
    assert.throws(
      () => startDesktopPreview({ enabled: true, appId: "different-app" }),
      /existing desktop bootstrap/,
    );
    host = startDesktopPreview({ enabled: true, appId: "preview-test" });
    client = createDesktopClient({ timeoutMs: 100 });
    assert.equal((await client.ready()).environmentId, "local-preview");
    assert.notEqual(host.context.sessionId, previousSession);
    assert.equal(await client.storage.get("note"), null);
    host.dispose();
    assert.equal(location.hash, "#existing=value");
    assert.deepEqual(history.state, { router: "preserved" });
    location.hash = "#desktop=real-host-bootstrap";
    assert.throws(
      () => startDesktopPreview({ enabled: true, appId: "preview-test" }),
      /existing desktop bootstrap/,
    );
  } finally {
    client?.destroy();
    host?.dispose();
    for (const [key, descriptor] of originals) {
      if (descriptor) Object.defineProperty(globalThis, key, descriptor);
      else delete globalThis[key];
    }
  }
});
