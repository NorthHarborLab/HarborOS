import { expect, test, type Page } from "@playwright/test";
import { installSession, json, primary } from "./helpers/session";

const source = {
  id: "repo",
  name: "Example",
  kind: "http",
  url: "https://repo.example.org/index.json",
  enabled: true,
  isBuiltin: false,
  packageCount: 1,
};

const iconUrl = "/api/system/apps/sources/repo/icon/mistyberry-photos?version=1.2.3";
const pkg = {
  appId: "mistyberry-photos",
  publisherKeyId: "official",
  name: "Photos",
  description: "Photo library",
  icon: "mistyberry:mistyberry-photos",
  version: "1.2.3",
  sourceId: source.id,
  sourceName: source.name,
  signatureTrusted: true,
  signatureVerified: false,
  capabilities: [],
  aptDependencies: [],
  sizeBytes: 1024,
  sha256: "a".repeat(64),
  iconUrl,
  downloadUrl: "https://repo.example.org/pool/mistyberry-photos.mbpkg",
};

async function openStore(page: Page, preferredLocale = "zh-CN", storeVersion?: string) {
  await installSession(page);
  await page.route("**/api/desktop/presence", (route) => json(route, {}));
  await page.route("**/api/desktop/companion/snapshot", (route) => json(route, {}));
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...primary,
      isAdmin: false,
      allowSudo: true,
      sudoActive: true,
      sudoExpiresAtMs: Date.now() + 60_000,
      preferredLocale,
      allowedAppIds: ["builtin-package-manager"],
    }),
  );
  await page.route("**/api/identity/auth/desktop-catalog**", (route) => json(route, { apps: [] }));
  const packageOrigin = "http://127.0.0.1:18082";
  const apps = storeVersion
    ? [
        {
          id: "mistyberry-store",
          name: "软件中心",
          kind: "system",
          description: "系统软件中心",
          icon: "mistyberry:app-store",
          version: storeVersion,
          entryUrl: `${packageOrigin}/packages/mistyberry-store/${storeVersion}/index.html`,
          protocolVersion: 1,
          permissions: [],
          navigation: { visible: false, sort: 20, categories: [] },
          defaultSize: { width: 1180, height: 760 },
          minSize: { width: 820, height: 540 },
        },
      ]
    : [];
  if (storeVersion) {
    await page.route("**/desktop-config.json", (route) =>
      json(route, {
        osName: "MistyBerry",
        packageOrigin,
        devPreviewOrigin: "http://127.0.0.1:18083",
      }),
    );
  }
  await page.route("**/api/desktop/catalog**", (route) => json(route, { apps }));
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator('.start-app[data-app-id="builtin-package-manager"]').click();
  return page.getByTestId("package-manager");
}

test("shows delayed loading and keeps the selected tab when collapsing", async ({ page }) => {
  let release!: () => void;
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  await page.route("**/api/system/apps/overview", async (route) => {
    await gate;
    await json(route, { installed: [], catalog: [], publishers: [], sources: [] });
  });
  const store = await openStore(page);
  await expect(store.getByText("正在加载软件包…")).toBeVisible();
  release();
  await expect(store.getByText("正在加载软件包…")).toBeHidden();
  await store.getByRole("button", { name: "收起侧栏" }).click();
  const catalog = store.getByRole("tab", { name: "软件仓库" });
  await catalog.click();
  await store.getByRole("button", { name: "展开侧栏" }).click();
  await expect(catalog).toHaveAttribute("aria-selected", "true");
});

test("the built-in software center shows the active system package version", async ({ page }) => {
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, { installed: [], catalog: [], publishers: [], sources: [] }),
  );
  const store = await openStore(page, "zh-CN", "1.1.7");
  await expect(store).toBeVisible();
  const win = page.locator(".desktop-window").filter({ has: store });
  await expect(win.locator(".window-titlebar .version-label")).toHaveText("1.1.7");
  await expect(win.locator("iframe")).toHaveCount(0);
});

test("JSON catalog selects one release, uses a scoped icon and installs by pinned identity", async ({
  page,
}) => {
  let install: unknown;
  let download: unknown;
  const remoteRequests: string[] = [];
  await page.route("https://repo.example.org/**", (route) => {
    remoteRequests.push(route.request().url());
    return route.abort();
  });
  await page.route("**" + iconUrl, (route) =>
    route.fulfill({
      contentType: "image/png",
      body: Buffer.from(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a7ioAAAAASUVORK5CYII=",
        "base64",
      ),
    }),
  );
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [],
      catalog: [pkg, { ...pkg, version: "1.1.0" }],
      publishers: [],
      sources: [source],
    }),
  );
  await page.route("**/api/system/apps/download-source", (route) => {
    download = route.request().postDataJSON();
    return json(route, {
      downloadedBytes: pkg.sizeBytes,
      totalBytes: pkg.sizeBytes,
      complete: true,
    });
  });
  await page.route("**/api/system/apps/install-source", (route) => {
    install = route.request().postDataJSON();
    return json(route, {}, 201);
  });
  const store = await openStore(page);
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  const card = store.locator("article.pkg-card");
  await expect(card).toHaveCount(1);
  await expect(card).toContainText(pkg.name);
  await expect(card).toContainText(pkg.description);
  await expect(card).toContainText("发布者受信");
  await expect(card).not.toContainText("已验签");
  await expect(card.locator("img")).toHaveAttribute("src", iconUrl);
  await expect
    .poll(() => card.locator("img").evaluate((el: HTMLImageElement) => el.naturalWidth))
    .toBe(1);
  await card.locator("summary").press("Enter");
  await expect(card.locator("code")).toBeVisible();
  await expect(card.locator("code")).toHaveText(pkg.downloadUrl);
  await card.getByRole("button", { name: "安装" }).click();
  await store.getByRole("dialog").getByRole("button", { name: "确认并安装" }).click();
  await expect
    .poll(() => install)
    .toEqual({
      sourceId: pkg.sourceId,
      appId: pkg.appId,
      version: pkg.version,
      publisherKeyId: pkg.publisherKeyId,
      sha256: pkg.sha256,
      grantedCapabilities: [],
      expectedUpdatedAtMs: 0,
      autoInstallAptDependencies: true,
    });
  await expect(store.locator(".queue")).toHaveCount(0);
  await expect(page.locator(".desktop-tip.success")).toContainText("安装成功");
  expect(download).toEqual({
    sourceId: pkg.sourceId,
    appId: pkg.appId,
    version: pkg.version,
    publisherKeyId: pkg.publisherKeyId,
    sha256: pkg.sha256,
    grantedCapabilities: [],
  });
  expect(remoteRequests).toEqual([]);
});

test("source save syncs immediately, retry preserves the saved source and a missing icon falls back", async ({
  page,
}) => {
  let saves = 0,
    syncs = 0;
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [],
      catalog: syncs >= 2 ? [{ ...pkg, signatureTrusted: false }] : [],
      publishers: [],
      sources: saves
        ? [{ ...source, lastError: syncs === 1 ? "package_source_failed" : null }]
        : [],
    }),
  );
  await page.route("**/api/system/apps/sources", (route) => {
    saves++;
    return json(route, source, 201);
  });
  await page.route("**/api/system/apps/sources/repo/refresh", (route) => {
    syncs++;
    return syncs === 1 ? json(route, { code: "package_source_failed" }, 502) : json(route, source);
  });
  await page.route("**" + iconUrl, (route) => route.fulfill({ status: 404 }));
  const store = await openStore(page, "en-US");
  await store.getByRole("tab", { name: "Updates" }).click();
  await expect(store.getByText("No updates available")).toBeVisible();
  await store.locator('[role="tab"][id$="-tab-sources"]').click();
  await store.getByRole("button", { name: "Add source" }).click();
  const dialog = store.getByRole("dialog");
  await dialog.getByLabel("Name", { exact: true }).fill(source.name);
  await dialog.getByPlaceholder(source.url).fill(source.url);
  await dialog.getByRole("button", { name: "Save and sync" }).click();
  await expect(page.getByRole("alert")).toContainText("Source saved but sync failed");
  await store.getByRole("button", { name: "Retry" }).click();
  await expect(page.getByRole("status")).toContainText("Source synced");
  expect(saves).toBe(1);
  expect(syncs).toBe(2);
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  const card = store.locator("article.pkg-card");
  await expect(card.getByRole("button", { name: "Install" })).toBeDisabled();
  await expect
    .poll(() => card.locator("img").evaluate((el: HTMLImageElement) => el.naturalWidth))
    .toBeGreaterThan(0);
  await expect(card.locator("img")).not.toHaveAttribute("src", iconUrl);
});

test("local JSON sources can be saved disabled without contacting the source", async ({ page }) => {
  const draft = {
    name: "Offline",
    kind: "local",
    url: "/srv/mistyberry/packages/index.json",
    enabled: false,
  };
  let saved: unknown;
  let syncs = 0;
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [],
      catalog: [],
      publishers: [],
      sources: saved ? [{ ...source, ...draft }] : [],
    }),
  );
  await page.route("**/api/system/apps/sources", (route) => {
    saved = route.request().postDataJSON();
    return json(route, { ...source, ...draft }, 201);
  });
  await page.route("**/api/system/apps/sources/repo/refresh", (route) => {
    syncs++;
    return json(route, source);
  });
  const store = await openStore(page);
  await store.locator('[role="tab"][id$="-tab-sources"]').click();
  await store.getByRole("button", { name: "添加包源" }).click();
  const dialog = store.getByRole("dialog");
  await dialog.getByLabel("名称", { exact: true }).fill(draft.name);
  await dialog.getByRole("combobox", { name: "类型" }).selectOption("local");
  await dialog.getByPlaceholder("/srv/mistyberry/packages").fill(draft.url);
  await dialog.getByRole("checkbox").uncheck();
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(store.locator(".source-table")).toContainText("已停用");
  expect(saved).toEqual(draft);
  expect(syncs).toBe(0);
});

test("verified built-in entries load the shipped icon before installation", async ({ page }) => {
  const builtIn = {
    ...pkg,
    sourceId: "local-default",
    signatureVerified: true,
    iconUrl: "/store-icons/mistyberry-photos.svg",
    downloadUrl: "/api/system/apps/local-repo/mistyberry-photos.mbpkg",
  };
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, { installed: [], catalog: [builtIn], publishers: [], sources: [] }),
  );
  const store = await openStore(page);
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  const card = store.locator("article.pkg-card");
  await expect(card).toContainText("已验签");
  await expect(card.locator("img")).toHaveAttribute("src", builtIn.iconUrl);
  await expect
    .poll(() => card.locator("img").evaluate((el: HTMLImageElement) => el.naturalWidth))
    .toBeGreaterThan(0);
});

const active = {
  ...pkg,
  activeVersion: "1.1.0",
  updatedAtMs: 17,
  publisherName: "Official",
  requestedCapabilities: ["files.read", "files.write", "old"],
  grantedCapabilities: ["files.read"],
  aptDependencies: [{ package: "libexample", minVersion: "1.1", satisfied: true }],
  widgets: [],
  fileHandlers: [],
  enabled: true,
  canUninstall: true,
};
const update = {
  ...pkg,
  capabilities: ["files.read", "files.write", "files.new"],
  aptDependencies: [{ package: "libexample", minVersion: "1.2", satisfied: false }],
};

test("pending upgrades respect search and keep the SDK sidebar collapsed on reopen", async ({
  page,
}) => {
  const browser = {
    appId: "mistyberry-browser",
    name: "MistyBerry Browser",
    icon: "lucide:globe",
    description: "隔离浏览器",
  };
  const api = {
    appId: "mistyberry-apiman",
    name: "MistyBerry ApiMan",
    icon: "mistyberry:api-client",
    description: "管理接口集合与环境变量，调试 HTTP、SSE 和 WebSocket",
  };
  const current = { appId: "current", name: "Current" };
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [
        { ...active, ...browser },
        { ...active, ...api, isSystemPackage: true },
        { ...active, ...current, activeVersion: pkg.version },
        active,
      ],
      catalog: [
        { ...update, ...browser },
        { ...update, ...api },
        { ...update, ...current },
        { ...update, signatureTrusted: false },
        { ...update, appId: "absent", installedVersion: "1.0.0" },
      ],
      publishers: [],
      sources: [source],
    }),
  );
  const store = await openStore(page);
  await store.getByRole("button", { name: /基础软件/ }).click();
  await expect(store.locator("article.pkg-card")).toHaveCount(1);
  const tab = store.getByRole("tab", { name: /待升级/ });
  await tab.click();
  const panel = store.locator("#store-panel-updates");
  await expect(panel.locator("article.pkg-card")).toHaveCount(2);
  await expect(panel).toContainText("2.0 KiB");
  const search = store.getByRole("textbox", { name: /搜索软件/ });
  await search.fill("not-found");
  await expect(panel.getByText("没有符合搜索条件的软件")).toBeVisible();
  await expect(panel.getByRole("button", { name: /一键升级/ })).toHaveCount(0);
  await search.fill("apiman");
  await expect(panel.locator("article.pkg-card")).toHaveCount(1);
  await expect(panel).toContainText("1.0 KiB");
  await panel.getByRole("button", { name: "一键升级 (1)" }).click();
  const review = store.getByRole("dialog");
  await expect(review).toContainText("MistyBerry ApiMan");
  await expect(review).not.toContainText("MistyBerry Browser");
  await review.getByRole("button", { name: "取消" }).click();
  await panel.locator("article.pkg-card").click();
  await expect(panel.getByRole("button", { name: /更新至 v1.2.3/ })).toBeVisible();
  await panel.getByRole("button", { name: /返回列表/ }).click();
  await store.getByRole("button", { name: "收起侧栏" }).click();
  await expect(tab).toHaveAttribute("title", "待升级 (2)");
  await expect(tab).toHaveAttribute("aria-selected", "true");
  await expect(search).toHaveValue("apiman");
  await page
    .locator(".desktop-window")
    .filter({ has: store })
    .locator(".window-titlebar .window-chrome-close")
    .click();
  await expect(store).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator('.start-app[data-app-id="builtin-package-manager"]').click();
  await store.getByRole("button", { name: "展开侧栏" }).click();
  await expect(tab).toContainText("2");
});

test("batch approval preserves denied permissions, pauses between chunks and retries only the failed item", async ({
  page,
}) => {
  const installs: Array<{ appId: string; grantedCapabilities: string[] }> = [];
  let chunks = 0;
  let releaseChunk!: () => void;
  const pauseGate = new Promise<void>((resolve) => {
    releaseChunk = resolve;
  });
  const other = { appId: "other", name: "Other" };
  await page.route("**" + iconUrl, (route) => route.fulfill({ status: 404 }));
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [
        installs.some((item) => item.appId === "mistyberry-photos")
          ? {
              ...active,
              activeVersion: pkg.version,
              updatedAtMs: 18,
              grantedCapabilities: ["files.read"],
            }
          : active,
        installs.filter((item) => item.appId === "other").length >= 2
          ? {
              ...active,
              ...other,
              activeVersion: pkg.version,
              updatedAtMs: 19,
              grantedCapabilities: ["files.read", "files.new"],
            }
          : { ...active, ...other },
      ],
      catalog: [update, { ...update, ...other }],
      publishers: [],
      sources: [source],
    }),
  );
  await page.route("**/api/system/apps/download-source", async (route) => {
    chunks++;
    if (chunks === 1) await pauseGate;
    return json(route, {
      downloadedBytes: chunks === 1 ? 512 : 1024,
      totalBytes: 1024,
      complete: chunks !== 1,
    });
  });
  await page.route("**/api/system/apps/install-source", (route) => {
    installs.push(route.request().postDataJSON());
    return installs.length === 2
      ? json(route, { message: "try again" }, 503)
      : json(route, {}, 201);
  });
  const store = await openStore(page);
  const updates = store.getByRole("tab", { name: /待升级/ });
  await expect(updates).toContainText("2");
  await updates.click();
  const all = store.locator("#store-panel-updates").getByRole("button", { name: /一键升级/ });
  await expect(all).toContainText("(2)");
  await all.click();
  const dialog = store.getByRole("dialog");
  await expect(dialog).toContainText("libexample 1.1 → 1.2");
  await expect(dialog).toContainText("移除 · old");
  await expect(dialog.getByRole("checkbox", { name: "files.write" }).first()).not.toBeChecked();
  await dialog.getByRole("button", { name: "取消" }).click();
  await expect(dialog).not.toBeVisible();
  expect(installs).toHaveLength(0);
  expect(chunks).toBe(0);
  await all.click();
  await dialog
    .getByRole("checkbox", { name: /files.new/ })
    .first()
    .uncheck();
  await dialog.getByRole("button", { name: "确认并安装" }).click();
  await expect.poll(() => chunks).toBe(1);
  const queueDialog = store.getByRole("dialog", { name: "安装任务" });
  await expect(queueDialog).toBeVisible();
  await expect(queueDialog).toContainText("0 / 2");
  await queueDialog.getByRole("button", { name: "暂停下载" }).click();
  releaseChunk();
  await expect(queueDialog.getByRole("button", { name: "继续下载" })).toBeVisible();
  await expect(queueDialog.getByRole("progressbar")).toHaveAttribute("value", "512");
  expect(installs).toHaveLength(0);
  expect(chunks).toBe(1);
  await page.keyboard.press("Escape");
  await expect(queueDialog).toBeVisible();
  await queueDialog.getByRole("button", { name: "继续下载" }).click();
  await expect(page.getByRole("alert")).toContainText("try again");
  await expect(page.locator(".desktop-tip.success")).toContainText("Photos v1.2.3 · 安装成功");
  await expect(queueDialog).toContainText("2 / 2");
  await expect(queueDialog).toContainText("try again");
  await queueDialog.getByRole("button", { name: "完成" }).click();
  await expect(store.locator(".queue")).toHaveCount(0);
  await expect(updates).toContainText("1");
  await expect(all).toContainText("(1)");
  await all.click();
  await store.getByRole("dialog").getByRole("button", { name: "确认并安装" }).click();
  await expect(page.locator(".desktop-tip.success").last()).toContainText(
    "Other v1.2.3 · 安装成功",
  );
  await expect(store.locator(".queue")).toHaveCount(0);
  await expect(store.getByText("暂无待升级的软件包")).toBeVisible();
  await expect(all).toHaveCount(0);
  expect(installs.map((item) => item.appId)).toEqual(["mistyberry-photos", "other", "other"]);
  expect(installs.map((item) => item.grantedCapabilities)).toEqual([
    ["files.read"],
    ["files.read", "files.new"],
    ["files.read", "files.new"],
  ]);
});

test("source ordering, release channel, lock and explicit historical rollback", async ({
  page,
}) => {
  await page.route("**" + iconUrl, (route) => route.fulfill({ status: 404 }));
  const mirror = { ...source, kind: "local", id: "mirror", name: "Mirror" };
  const rollback = { ...pkg, sourceId: mirror.id, sourceName: mirror.name, version: "1.0.0" };
  let installed: unknown;
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [active],
      catalog: [
        pkg,
        { ...rollback, version: "1.2.1" },
        rollback,
        { ...rollback, version: "2.0.0-beta.1" },
      ],
      publishers: [],
      sources: [source, mirror],
    }),
  );
  await page.route("**/api/system/apps/install-source", (route) => {
    installed = route.request().postDataJSON();
    return json(route, {}, 201);
  });
  const store = await openStore(page);
  const sources = store.locator('[role="tab"][id$="-tab-sources"]');
  await sources.click();
  await store.getByRole("button", { name: "提高优先级 Mirror" }).click();
  await expect(store.locator(".source-table tbody tr").first()).toContainText("Mirror");
  await store.locator('[role="tab"][id$="-tab-installed"]').click();
  await expect(store.locator("article")).toContainText("可更新 v1.2.1");
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  await store.getByRole("button", { name: "包含测试版" }).click();
  await expect(store.getByText(/2.0.0-beta.1/).first()).toBeVisible();
  await store.locator('[role="tab"][id$="-tab-installed"]').click();
  await store.locator("article").click();
  await store.getByRole("button", { name: "锁定当前版本" }).click();
  await expect(store.getByRole("button", { name: "解除版本锁定" })).toBeVisible();
  await store.locator(".versions summary").click();
  await expect(store.getByRole("tab", { name: /待升级/ })).toHaveText("待升级");
  await expect(store.locator(".versions")).toContainText("已锁定");
  await expect(store.locator(".versions button")).toHaveCount(0);
  await store.getByRole("button", { name: "解除版本锁定" }).click();
  await store.getByRole("button", { name: "回退", exact: true }).click();
  await expect(store.getByRole("dialog")).toContainText("当前版本将保留");
  expect(installed).toBeUndefined();
  await store.getByRole("button", { name: "确认回退" }).click();
  await expect
    .poll(() => installed)
    .toMatchObject({
      appId: pkg.appId,
      version: "1.0.0",
      allowDowngrade: true,
      sourceId: "mirror",
    });
});

test("index pins show trust state and block expired metadata", async ({ page }) => {
  await page.route("**" + iconUrl, (route) => route.fulfill({ status: 404 }));
  const pinned = {
    ...source,
    indexKeyId: "official",
    indexVerified: true,
    indexExpiresAtMs: Date.now() - 1000,
  };
  const publisher = { keyId: "official", name: "MistyBerry" };
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [],
      catalog: [pkg],
      publishers: [publisher],
      sources: [pinned],
    }),
  );
  const store = await openStore(page);
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  await expect(store.locator("article")).toContainText("索引不可用");
  await expect(store.locator("article button")).toHaveCount(0);
  await store.locator('[role="tab"][id$="-tab-sources"]').click();
  await expect(store.locator(".source-table")).toContainText("索引已过期");
  await store.getByRole("button", { name: "编辑" }).click();
  const dialog = store.getByRole("dialog");
  await expect(dialog.getByRole("combobox", { name: "索引签名密钥" })).toHaveValue("official");
  await expect(dialog).toContainText("删除包源后重新创建");
});

test("catalog pages cover a fixed repository without repeated overview requests", async ({
  page,
}, testInfo) => {
  let requests = 0;
  const catalog = Array.from({ length: 1001 }, (_, i) => ({
    ...pkg,
    appId: "photo-" + i,
    name: "Photo #" + i,
    iconUrl: null,
  }));
  await page.route("**/api/system/apps/overview", (route) => {
    requests++;
    return json(route, { installed: [], catalog, publishers: [], sources: [source] });
  });
  const store = await openStore(page);
  const begin = Date.now();
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  const cards = store.locator("article .pkg-card-title strong");
  await expect(cards).toHaveCount(24);
  const firstPaintMs = Date.now() - begin;
  const names: string[] = [];
  const next = store.getByRole("button", { name: "下一页" });
  for (let i = 0; i < Math.ceil(catalog.length / 24); i++) {
    if (i) await next.click();
    names.push(...(await cards.allTextContents()));
  }
  await expect(next).toBeDisabled();
  expect(names).toEqual(catalog.map((item) => item.name));
  expect(requests).toBe(1);
  const heap = await page.evaluate(
    () =>
      (performance as Performance & { memory?: { usedJSHeapSize: number } }).memory?.usedJSHeapSize,
  );
  await testInfo.attach("catalog-page-sample", {
    contentType: "application/json",
    body: JSON.stringify({ packages: names.length, requests, firstPaintMs, heap }),
  });
  await store.getByRole("textbox").fill("Photo #993");
  await expect(cards).toHaveText(["Photo #993"]);
});

test("local approval keeps the file and manifest together when preflights finish out of order", async ({
  page,
}) => {
  let started = false;
  let releaseFirst!: () => void;
  const first = new Promise<void>((resolve) => {
    releaseFirst = resolve;
  });
  let installed: unknown;
  const archive = (letter: string) => ({
    name: letter + ".mbpkg",
    mimeType: "application/octet-stream",
    buffer: Buffer.from(letter),
  });
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [active],
      catalog: [],
      publishers: [],
      sources: [],
    }),
  );
  await page.route("**/api/system/apps/preflight", async (route) => {
    const label = Buffer.from(route.request().postDataJSON().contentBase64, "base64").toString();
    if (label === "A") {
      started = true;
      await first;
    }
    return json(route, {
      ...pkg,
      name: "Package " + label,
      version: label === "A" ? "2.0.0" : "1.0.0",
      installedVersion: active.activeVersion,
      capabilities: [label],
    });
  });
  await page.route("**/api/system/apps/install", (route) => {
    installed = route.request().postDataJSON();
    return json(route, {}, 201);
  });
  const store = await openStore(page);
  await store.getByRole("button", { name: "本地安装 .mbpkg" }).click();
  const dialog = store.getByRole("dialog");
  const picker = dialog.locator('input[type="file"]');
  await picker.setInputFiles(archive("A"));
  await expect.poll(() => started).toBe(true);
  await picker.setInputFiles(archive("B"));
  await expect(dialog).toContainText("Package B");
  const delayed = page.waitForResponse("**/api/system/apps/preflight");
  releaseFirst();
  await (await delayed).finished();
  await expect(dialog).not.toContainText("Package A");
  await dialog.getByRole("button", { name: "确认回退" }).click();
  await expect
    .poll(() => installed)
    .toEqual({
      fileName: "B.mbpkg",
      contentBase64: archive("B").buffer.toString("base64"),
      grantedCapabilities: ["B"],
      autoInstallAptDependencies: true,
      allowDowngrade: true,
      expectedUpdatedAtMs: active.updatedAtMs,
    });
});

test("lost update receipt reconciles the installed version while ambiguous reinstall needs a fresh review", async ({
  page,
}) => {
  let attempts = 0;
  const expectedUpdates: number[] = [];
  const local = { ...source, kind: "local" };
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [attempts ? { ...active, activeVersion: pkg.version, updatedAtMs: 18 } : active],
      catalog: [{ ...pkg, iconUrl: null }],
      publishers: [],
      sources: [local],
    }),
  );
  await page.route("**/api/system/apps/install-source", (route) => {
    attempts++;
    expectedUpdates.push(route.request().postDataJSON().expectedUpdatedAtMs);
    return json(route, { message: "response lost" }, 502);
  });
  const store = await openStore(page);
  await store.locator('[role="tab"][id$="-tab-catalog"]').click();
  await store.getByRole("button", { name: "更新", exact: true }).click();
  const approve = store.getByRole("button", { name: "确认并安装" });
  await approve.click();
  await expect(page.locator(".desktop-tip.success")).toContainText("Photos v1.2.3 · 安装成功");
  await expect(store.locator(".queue")).toHaveCount(0);
  await store.getByRole("button", { name: "重装", exact: true }).click();
  await approve.click();
  await expect(page.getByRole("alert")).toContainText("未收到可靠的重装回执");
  await expect(store.locator(".queue")).toHaveCount(0);
  expect(expectedUpdates).toEqual([17, 18]);
});

test("update badges wrap before squeezing the installed package name or version", async ({
  page,
}) => {
  const identity = { appId: "mistyberry-apiman", name: "MistyBerry ApiMan", icon: "mistyberry:api-client" };
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, {
      installed: [
        {
          ...active,
          ...identity,
          hasBackend: true,
          runtimeState: "stopped",
          description: "管理接口集合与环境变量，调试 HTTP、SSE 和 WebSocket，导入导出 .http 文件",
        },
      ],
      catalog: [{ ...update, ...identity, version: "1.1.1" }],
      publishers: [],
      sources: [source],
    }),
  );
  const store = await openStore(page);
  const card = store.locator("article.pkg-card");
  await expect(card.locator(".pill.update")).toContainText("可更新 v1.1.1");
  await expect(card.locator(".pill.ok")).toHaveText("已启用");
  for (const width of [296, 276, 480]) {
    await store.locator(".card-grid").evaluate((el, w) => {
      el.style.gridTemplateColumns = w + "px";
    }, width);
    await page
      .locator("html")
      .evaluate(
        (el, theme) => el.setAttribute("data-theme", theme),
        width === 296 ? "dark" : "light",
      );
    const layout = await card.evaluate((el) => {
      const lines = (selector: string) => {
        const range = document.createRange();
        range.selectNodeContents(el.querySelector(selector)!);
        return range.getClientRects().length;
      };
      const title = el.querySelector(".pkg-card-title")!.getBoundingClientRect();
      const badges = el.querySelector(".head-pills")!.getBoundingClientRect();
      return {
        name: lines(".pkg-card-title strong"),
        version: lines(".pkg-card-title small"),
        overflow: el.scrollWidth > el.clientWidth,
        wrapped: badges.top >= title.bottom,
      };
    });
    expect(layout).toEqual({ name: 1, version: 1, overflow: false, wrapped: width < 480 });
  }
});
