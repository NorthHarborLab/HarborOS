import type { DesktopLocalFileEntry } from "@desktop/contracts";
import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./helpers/session";
import { storageManagementApp } from "./helpers/storageManagement";

const home = "/home/test";
function entry(name: string, directory = false): DesktopLocalFileEntry {
  return {
    path: `${home}/${name}`,
    parentPath: home,
    name,
    extension: directory ? "" : ".txt",
    entryKind: directory ? "directory" : "file",
    sizeBytes: 1024,
    sizeIndexed: false,
    recursiveFileCount: 0,
    recursiveDirectoryCount: 0,
    unixMode: 420,
    modeText: "rw-r--r--",
    modeOctal: "0644",
    ownerName: "test",
    groupName: "test",
    isHidden: false,
    isReadOnly: false,
    writable: true,
    symlinkTarget: null,
    contentType: "text/plain",
    modifiedAt: "2026-10-15T00:00:00Z",
  };
}

async function openFiles(page: Page, themeMode: "light" | "dark", refresh?: Promise<void>) {
  await installSession(page);
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps, storageManagementApp("local-files")],
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["local-files"],
      themeMode,
      version: 1,
    }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        {
          resource: "storage.local-file",
          actions: ["read", "create", "copy", "edit", "move", "delete"],
        },
      ],
    }),
  );
  const items = [
    entry("data.txt"),
    ...Array.from({ length: 20 }, (_, i) => entry("folder-" + i, true)),
  ];
  await page.route("**/api/storage/local-files/**", async (route) => {
    const url = new URL(route.request().url());
    switch (url.pathname.split("local-files/")[1]) {
      case "delete-jobs":
        return json(route, { items: [], total: 0 });
      case "places":
        if (refresh) await refresh;
        return json(route, {
          homePath: home,
          hostName: "host",
          operatingSystem: "Linux",
          supportsUnixMode: true,
          places: [],
          mounts: [],
        });
      case "index/status":
        return json(route, {
          databasePath: "db",
          databaseBytes: 0,
          totalEntries: 0,
          scanningCount: 0,
          roots: [],
        });
      case "entries": {
        const path = url.searchParams.get("path");
        if (refresh && path === home) await refresh;
        const visible = refresh
          ? path && path !== home
            ? [entry("inside.txt")]
            : [items[0]!, items[1]!, entry(path ? "fresh.txt" : "snapshot.txt")]
          : items;
        return json(route, {
          currentPath: path || home,
          parentPath: null,
          writable: true,
          blockedReason: null,
          indexed: Boolean(refresh),
          breadcrumbs: [],
          items: visible,
          total: visible.length,
          page: 1,
          pageSize: 50,
        });
      }
      case "properties":
        return json(route, {
          entry: { ...entry("data (副本).txt"), sizeBytes: 512 },
          accessedAt: items[0]!.modifiedAt,
          blockedWriteReason: null,
          supportsUnixMode: true,
          directChildCount: 0,
        });
      default:
        return route.fulfill({ status: 404 });
    }
  });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "MistyBerry File" }).click();
  const frame = page.frameLocator('iframe[aria-label="MistyBerry File"]');
  await expect(frame.locator(".lf-entry-name").first()).toHaveText("data.txt", { timeout: 20000 });
  return { frame, items };
}

test("local files layout shows compact row actions and clamps the last grid menu in a dark window", async ({
  page,
}) => {
  const { frame } = await openFiles(page, "dark");
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(frame.locator(".lf-entry-name").first()).toHaveCSS("cursor", "pointer");
  const actions = frame.locator(".table-row-actions:visible").first();
  await expect(actions.locator("button")).toHaveText(["属性", "重命名", "更多"]);
  await actions.getByRole("button", { name: "更多" }).click();
  await expect(frame.getByRole("menuitem", { name: "下载" })).toBeVisible();
  await expect(frame.getByRole("menuitem", { name: "删除" })).toBeVisible();
  await expect(frame.getByRole("menuitem", { name: "复制到…" })).toBeVisible();
  await page.keyboard.press("Escape");
  await frame.getByRole("button", { name: "图标网格视图" }).click();
  const cards = frame.locator(".lf-card");
  const index = await cards.evaluateAll((nodes) =>
    nodes.reduce(
      (best, node, i) =>
        node.getBoundingClientRect().right >= nodes[best]!.getBoundingClientRect().right ? i : best,
      0,
    ),
  );
  await cards.nth(index).click({ button: "right", position: { x: 116, y: 75 } });
  const menu = frame.locator(".lf-context-menu");
  await expect(menu).toBeVisible();
  expect(
    await menu.evaluate((el) => {
      const rect = el.getBoundingClientRect();
      return (
        rect.left >= 8 &&
        rect.top >= 8 &&
        rect.right <= innerWidth - 8 &&
        rect.bottom <= innerHeight - 8
      );
    }),
  ).toBe(true);
  await menu.getByText("删除").click();
  await expect(frame.getByRole("dialog")).toBeVisible();
});

test("local files layout shows one noninteractive target and reports real copy progress to the task center", async ({
  page,
}) => {
  const { frame, items } = await openFiles(page, "light");
  const copied = entry("data (副本).txt");
  let finish!: () => void;
  const hold = new Promise<void>((resolve) => {
    finish = resolve;
  });
  await page.route("**/api/storage/local-files/copy", async (route) => {
    await hold;
    items.push(copied);
    await json(route, { affectedCount: 1, targetPaths: [copied.path] });
  });
  try {
    await frame.locator(".lf-entry-name").first().click();
    await page.keyboard.press("Control+c");
    await page.keyboard.press("Control+v");
    const ghost = frame.locator(".lf-ghost .lf-entry-cell").first();
    await expect(ghost).toContainText(copied.name);
    await expect(ghost.locator("progress")).toHaveAttribute("value", "50");
    await frame.getByRole("button", { name: "图标网格视图" }).click();
    await expect(frame.locator(".lf-card.lf-ghost")).toBeDisabled();
    await expect(frame.locator(".lf-card.lf-ghost progress")).toHaveAttribute("value", "50");
    await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
    const center = page.getByRole("dialog", { name: "任务与下载中心" });
    await expect(center.getByText("复制 data.txt", { exact: true })).toBeVisible();
    await expect(center.locator('[role="progressbar"][aria-valuenow="50"]')).toBeVisible();
  } finally {
    finish();
  }
  await expect(frame.locator(".lf-ghost")).toHaveCount(0);
  await expect(frame.locator(".lf-card").filter({ hasText: copied.name })).toBeEnabled();
});

test("mixed copies show a target for each item and aggregate directory progress", async ({
  page,
}) => {
  const { frame, items } = await openFiles(page, "light");
  const copies = [entry("folder-0 (副本)", true), entry("data (副本).txt")];
  let finish!: () => void;
  const hold = new Promise<void>((resolve) => {
    finish = resolve;
  });
  await page.route("**/api/storage/local-files/properties?**", (route) => {
    const path = new URL(route.request().url()).searchParams.get("path");
    const source = items[1]!;
    return json(route, {
      entry: path === source.path ? source : copies[0],
      accessedAt: source.modifiedAt,
      blockedWriteReason: null,
      supportsUnixMode: true,
      directChildCount: path === source.path ? 4 : 2,
    });
  });
  await page.route("**/api/storage/local-files/copy", async (route) => {
    await hold;
    items.push(...copies);
    await json(route, { affectedCount: 2, targetPaths: copies.map((item) => item.path) });
  });
  await frame.getByRole("button", { name: "图标网格视图" }).click();
  const cards = frame.locator(".lf-card");
  await cards.nth(1).click();
  await cards.first().click({ modifiers: ["Control"] });
  try {
    await page.keyboard.press("Control+c");
    await page.keyboard.press("Control+v");
    const targets = frame.locator(".lf-card.lf-ghost");
    await expect(targets.locator(".lf-card-name")).toHaveText(copies.map((item) => item.name));
    await expect(targets.first().locator("progress")).toHaveAttribute("value", "50");
    await expect(targets.last()).toBeDisabled();
    await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
    const center = page.getByRole("dialog", { name: "任务与下载中心" });
    await expect(center.getByText("复制 2 项", { exact: true })).toBeVisible();
    await expect(center.getByText(/直属项 2\/4/)).toBeVisible();
    await expect(center.locator('[role="progressbar"][aria-valuenow="25"]')).toBeVisible();
  } finally {
    finish();
  }
  await expect(frame.locator(".lf-ghost")).toHaveCount(0);
  for (const item of copies) await expect(cards.filter({ hasText: item.name })).toBeEnabled();
});

test("task center cancels a multi-file upload and removes its pending targets", async ({
  page,
}) => {
  const { frame } = await openFiles(page, "light");
  let release!: () => void;
  const hold = new Promise<void>((resolve) => {
    release = resolve;
  });
  let aborted = false;
  await page.route("**/api/storage/local-files/upload-sessions**", async (route) => {
    const request = route.request();
    if (request.method() === "DELETE") {
      aborted = true;
      return json(route, { aborted: true });
    }
    if (request.method() === "PUT") {
      await hold;
      return json(route, { sessionId: "upload_123", partNumber: 2, uploadedParts: [1, 2] });
    }
    return json(route, {
      sessionId: "upload_123",
      targetPath: home + "/first.bin",
      totalBytes: 8,
      chunkSizeBytes: 4,
      totalParts: 2,
      uploadedParts: [1],
      expiresAt: "2099-01-01T00:00:00Z",
    });
  });
  try {
    await frame.getByRole("button", { name: "图标网格视图" }).click();
    await frame.getByTestId("local-file-upload-files-input").setInputFiles(
      ["first.bin", "second.bin"].map((name) => ({
        name,
        mimeType: "application/octet-stream",
        buffer: Buffer.alloc(8),
      })),
    );
    await expect(frame.locator(".lf-card.lf-ghost")).toHaveCount(2);
    await expect(frame.locator(".lf-card.lf-ghost progress").first()).toHaveAttribute(
      "value",
      "50",
    );
    await expect(frame.locator(".lf-transfer-tray")).toHaveCount(0);
    await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
    const center = page.getByRole("dialog", { name: "任务与下载中心" });
    await expect(center.locator('[role="progressbar"][aria-valuenow="25"]')).toBeVisible();
    await center.getByRole("button", { name: "取消：上传 2 项" }).click();
  } finally {
    release();
  }
  await expect.poll(() => aborted).toBe(true);
  await expect(frame.locator(".lf-ghost")).toHaveCount(0);
});

test("local download passes the actual response bytes to the browser and completes in the shell", async ({
  page,
}) => {
  await page.addInitScript(() =>
    Object.defineProperty(window, "showSaveFilePicker", { value: undefined }),
  );
  const { frame } = await openFiles(page, "light");
  const url = "/api/storage/local-files/download/test_download";
  await page.route("**/api/storage/local-files/download-ticket", (route) =>
    json(route, {
      ticket: "test_download",
      fileName: "data.txt",
      downloadUrl: url,
      isArchiveStream: false,
      expiresAt: "2099-01-01T00:00:00Z",
    }),
  );
  await page.route("**" + url, (route) =>
    route.fulfill({ body: "test-data", contentType: "text/plain" }),
  );
  await frame.locator(".lf-entry-name").first().click();
  const downloaded = page.waitForEvent("download", { timeout: 10000 });
  await frame.getByTestId("local-file-toolbar-download").click();
  const download = await downloaded;
  expect(download.suggestedFilename()).toBe("data.txt");
  const stream = await download.createReadStream();
  let body = "";
  for await (const bytes of stream) body += String(bytes);
  expect(body).toBe("test-data");
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  const center = page.getByRole("dialog", { name: "任务与下载中心" });
  await expect(center.locator(".task-row").filter({ hasText: "下载 data.txt" })).toContainText(
    "已完成",
  );
});

test("local files layout adapts commands to selection and clipboard in a narrow window", async ({
  page,
}) => {
  const { frame, items } = await openFiles(page, "light");
  const bar = frame.getByTestId("local-file-command-bar");
  const handle = await page.locator(".resize-se").boundingBox();
  if (!handle) throw new Error("Missing resize handle");
  const x = handle.x + handle.width / 2;
  const y = handle.y + handle.height / 2;
  const width = await bar.evaluate((node) => node.clientWidth);
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x - width + 840, y - 60, { steps: 8 });
  await page.mouse.up();
  await expect.poll(() => bar.evaluate((node) => node.clientWidth)).toBeLessThan(880);
  const actions = bar.getByRole("group", { name: "文件操作" });
  const menu = frame.locator(".lf-context-menu");
  const fit = async () => {
    const measurements = await bar.evaluate((node) => {
      const bounds = node.getBoundingClientRect();
      return {
        width: bounds.width,
        height: bounds.height,
        clipped: [...node.querySelectorAll("button")].some(
          (button) =>
            button.getBoundingClientRect().right > bounds.right ||
            button.getBoundingClientRect().left < bounds.left,
        ),
      };
    });
    expect(measurements.height).toBe(40);
    expect(measurements.width).toBeLessThan(880);
    expect(measurements.clipped).toBe(false);
  };
  await expect(actions.locator("button")).toHaveText(["新建文件夹", "上传", "回收站"]);
  await fit();
  await actions.getByText("上传").click();
  await expect(menu.locator("button")).toHaveText(["上传文件", "上传文件夹"]);
  await page.keyboard.press("Escape");
  await expect(menu).toHaveCount(0);
  await frame.locator(".lf-path-bar").click({ button: "right" });
  await expect(menu.locator("button")).toHaveText([
    "在此打开终端",
    "MistyBerry Code",
    "MistyBerry Agent",
    "远程传输",
  ]);
  await page.keyboard.press("Escape");
  await frame.locator(".lf-entry-name").first().click();
  await expect(actions.getByText("预览 / 编辑")).toBeVisible();
  await expect(actions.getByText("下载", { exact: true })).toBeVisible();
  await actions.getByText("更多").click();
  await expect(menu.getByText("属性与权限")).toBeVisible();
  await expect(menu.getByText("重命名")).toBeVisible();
  await page.keyboard.press("Escape");
  await actions.getByRole("button", { name: "复制", exact: true }).click();
  await expect(actions.getByText("粘贴 (1)")).toBeVisible();
  await expect(frame.getByRole("status").filter({ hasText: "剪贴板" })).toHaveCount(0);
  await fit();
  await frame.getByTestId("local-file-clear-selection").click();
  await expect(actions.getByText("粘贴 (1)")).toBeVisible();
  await frame.getByTestId("local-file-clear-clipboard").click();
  await expect(actions.locator("button")).toHaveText(["新建文件夹", "上传", "回收站"]);
  await frame.locator(".lf-type-label").nth(1).click({ button: "right" });
  await expect(menu.getByText("MistyBerry Agent")).toBeVisible();
  await expect(actions.getByText("打开目录")).toBeVisible();
  await page.keyboard.press("Escape");
  items.push({ ...entry("data.zip"), extension: ".zip" });
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await frame.getByRole("button", { name: "图标网格视图" }).click();
  const cards = frame.locator(".lf-card");
  await cards.filter({ hasText: "data.zip" }).click();
  await expect(actions.getByText("浏览归档")).toBeVisible();
  await actions.getByText("更多").click();
  await expect(menu.getByText("解压到…")).toBeVisible();
  await page.keyboard.press("Escape");
  await cards.first().click({ modifiers: ["Control"] });
  await expect(bar.getByText("已选中 2 项")).toBeVisible();
  await expect(actions.getByText("打包下载")).toBeVisible();
  await expect(actions.getByText("浏览归档")).toHaveCount(0);
  await actions.getByText("更多").click();
  await expect(menu.locator("button")).toHaveText(["压缩为…", "复制到…", "移动到…"]);
  await page.keyboard.press("Escape");
  await cards.first().click({ button: "right" });
  await expect(menu.getByText("打包下载")).toBeVisible();
  await expect(menu.getByText(/重命名|属性|预览|MistyBerry/)).toHaveCount(0);
  await fit();
  await page.keyboard.press("Escape");
  const grid = frame.locator(".lf-cards-wrap");
  await grid.click({ position: { x: 4, y: 4 } });
  await expect(actions.locator("button")).toHaveText(["新建文件夹", "上传", "回收站"]);
  await grid.click({ position: { x: 4, y: 4 }, button: "right" });
  await expect(menu.getByText("远程传输")).toBeVisible();
});

test("personal snapshot appears before places and live results preserve selection", async ({
  page,
}) => {
  let release!: () => void;
  const refresh = new Promise<void>((resolve) => {
    release = resolve;
  });
  const { frame } = await openFiles(page, "light", refresh);
  try {
    await expect(frame.getByText("snapshot.txt", { exact: true })).toBeVisible();
    await frame.locator(".lf-entry-name").first().click();
    await expect(frame.locator(".lf-cmd-pill.selection")).toHaveText("已选中 1 项");
  } finally {
    release();
  }
  await expect(frame.getByText("fresh.txt", { exact: true })).toBeVisible();
  await expect(frame.locator(".lf-cmd-pill.selection")).toHaveText("已选中 1 项");
  await expect(frame.locator(".lf-entry-name")).not.toContainText(["snapshot.txt"]);
});

test("late home refresh cannot replace a newly opened directory", async ({ page }) => {
  let release!: () => void;
  const refresh = new Promise<void>((resolve) => {
    release = resolve;
  });
  const { frame } = await openFiles(page, "light", refresh);
  const response = page.waitForResponse(
    (r) =>
      r.url().includes("local-files/entries?") &&
      new URL(r.url()).searchParams.get("path") === home,
  );
  try {
    await frame.locator(".lf-entry-name").nth(1).dblclick();
    await expect(frame.locator(".lf-entry-name")).toHaveText(["inside.txt"]);
  } finally {
    release();
  }
  await response;
  await frame.getByRole("button", { name: "图标网格视图" }).click();
  await expect(frame.locator(".lf-card-name")).toHaveText(["inside.txt"]);
});

for (const mode of ["list", "grid"]) {
  test("local files layout supports range and marquee selection in " + mode, async ({ page }) => {
    const { frame } = await openFiles(page, "light");
    if (mode === "grid") await frame.getByRole("button", { name: "图标网格视图" }).click();
    const items = frame.locator(mode === "grid" ? ".lf-card" : ".lf-entry-name");
    const count = frame.locator(".lf-cmd-pill.selection");
    await items.nth(0).click();
    await items.nth(2).click({ modifiers: ["Control"] });
    await expect(count).toHaveText("已选中 2 项");
    await items.nth(4).click({ modifiers: ["Control", "Shift"] });
    await expect(count).toHaveText("已选中 4 项");
    await items.nth(1).click({ modifiers: ["Shift"] });
    await expect(count).toHaveText("已选中 2 项");
    await items.nth(1).click({ modifiers: ["Control"] });
    await expect(count).toHaveText("已选中 1 项");
    const start = (await items.first().boundingBox())!;
    const end = (await items.nth(1).boundingBox())!;
    await page.mouse.move(start.x + (mode === "grid" ? -4 : 4), start.y + start.height / 2);
    await page.mouse.down();
    await page.mouse.move(end.x + end.width / 2, end.y + end.height / 2, { steps: 6 });
    await expect(frame.locator(".lf-marquee")).toBeVisible();
    await page.mouse.up();
    await expect(count).toHaveText("已选中 2 项");
    if (mode === "grid")
      await expect(frame.locator(".lf-card.selected .lf-card-name")).toHaveText([
        "data.txt",
        "folder-0",
      ]);
    else
      await expect(
        frame.locator(".lf-file-row .vxe-cell--checkbox.is--checked:visible"),
      ).toHaveCount(2);
    const third = (await items.nth(2).boundingBox())!;
    await page.keyboard.down("Control");
    await page.mouse.move(end.x + 5, end.y + end.height / 2);
    await page.mouse.down();
    await page.mouse.move(third.x + 16, third.y + third.height / 2, { steps: 5 });
    await page.mouse.up();
    await page.keyboard.up("Control");
    await expect(count).toHaveText("已选中 2 项");
    await page.mouse.move(start.x + 6, start.y + start.height / 2);
    await page.mouse.down();
    await page.mouse.move(third.x + 16, third.y + third.height / 2, { steps: 5 });
    await expect(count).toHaveText("已选中 3 项");
    await page.keyboard.press("Escape");
    await page.mouse.up();
    await expect(count).toHaveText("已选中 2 项");
    if (mode === "list") await frame.getByRole("button", { name: "图标网格视图" }).click();
    await expect(frame.locator(".lf-card.selected .lf-card-name")).toHaveText([
      "data.txt",
      "folder-1",
    ]);
    await frame.getByRole("button", { name: "列表视图" }).click();
    await expect(frame.locator(".lf-file-row .vxe-cell--checkbox.is--checked:visible")).toHaveCount(
      2,
    );
    await page.keyboard.press("Control+a");
    await expect(count).toHaveText("已选中 21 项");
    await page.keyboard.press("Escape");
    await expect(count).toHaveCount(0);
  });
}

test("local files layout submits deletion, shows server progress and restores by trash id", async ({
  page,
}) => {
  const { frame, items } = await openFiles(page, "light");
  const first = items[0]!;
  const job = {
    id: "job1",
    status: "running",
    total: 2,
    deletedCount: 1,
    failedCount: 0,
    createdAt: new Date().toISOString(),
    permanent: false,
  };
  const trash = {
    id: "a81bf356123448db815394c85b1cdba1",
    originalPath: first.path,
    deletedAt: job.createdAt,
    isDirectory: false,
  };
  const second = items[1]!;
  const records = [
    trash,
    { ...trash, id: "39fcac892eba420f9af7bc180c0a0f64", originalPath: second.path },
  ];
  const restoreJob = { ...job, id: "restore1", deletedCount: 0, restoredCount: 1 };
  let restoring = false;
  let removed = false;
  let restored = false;
  let finished = false;
  let body: object | undefined;
  await page.route("**/api/storage/local-files/delete-jobs**", (route) => {
    const req = route.request();
    if (req.method() === "POST") {
      body = req.postDataJSON();
      removed = true;
      items.splice(0, 2);
      return json(route, job);
    }
    const url = new URL(req.url());
    const restoreStatus = restored
      ? {
          ...restoreJob,
          restoredCount: 2,
          status: "succeeded",
          completedAt: new Date().toISOString(),
        }
      : restoreJob;
    if (url.pathname.endsWith("/restore1")) return json(route, restoreStatus);
    const snapshot = finished
      ? { ...job, status: "succeeded", deletedCount: 2, completedAt: new Date().toISOString() }
      : job;
    if (url.pathname.endsWith("/job1")) return json(route, snapshot);
    const rows =
      removed && (url.searchParams.get("view") === "history") === finished ? [snapshot] : [];
    if (restoring && (url.searchParams.get("view") === "history") === restored)
      rows.unshift(restoreStatus);
    return json(route, { items: rows, total: rows.length });
  });
  await page.route("**/api/storage/local-files/trash**", (route) => {
    return json(route, {
      items: restored ? [] : records,
      total: restored ? 0 : 2,
      snapshot: "b".repeat(64),
    });
  });
  await page.route("**/api/storage/local-files/restore-jobs", (route) => {
    expect(route.request().method()).toBe("POST");
    expect(route.request().postDataJSON()).toEqual({ ids: records.map((item) => item.id) });
    restoring = true;
    return json(route, restoreJob);
  });
  const names = frame.locator(".lf-entry-name");
  await names.first().click();
  await names.nth(1).click({ modifiers: ["Control"] });
  await frame.getByRole("button", { name: "删除", exact: true }).click();
  const confirmation = frame.getByRole("dialog", { name: "确认删除" });
  await expect(confirmation.getByRole("checkbox")).not.toBeChecked();
  await confirmation.getByRole("checkbox").check();
  await expect(confirmation.getByRole("button", { name: "永久删除", exact: true })).toBeVisible();
  await confirmation.getByRole("button", { name: "取消", exact: true }).click();
  await expect(confirmation).toBeHidden();
  await frame.getByRole("button", { name: "删除", exact: true }).click();
  await expect(confirmation.getByRole("checkbox")).not.toBeChecked();
  await confirmation.getByRole("button", { name: "移入回收站" }).click();
  await expect(confirmation).toBeHidden();
  expect(body).toEqual({ paths: [first.path, home + "/folder-0"], sudo: false, permanent: false });
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  const center = page.getByRole("dialog", { name: "任务与下载中心" });
  await expect(center.getByText("移入回收站 2 项", { exact: true })).toBeVisible();
  await expect(center.locator('[role="progressbar"][aria-valuenow="50"]')).toBeVisible();
  finished = true;
  await expect(center.locator(".task-row").filter({ hasText: "移入回收站 2 项" })).toContainText(
    "已完成",
  );
  await page.keyboard.press("Escape");
  await expect(names.first()).toHaveText("folder-1");
  await frame.getByRole("button", { name: "回收站", exact: true }).click();
  const bin = frame.getByRole("dialog", { name: "回收站" });
  await expect(bin.getByText(first.path, { exact: false }).first()).toBeVisible();
  await bin.getByRole("button", { name: "清空回收站（2）" }).click();
  await expect(bin.getByRole("alert")).toContainText(
    "清空回收站，永久删除全部 2 项？删除后无法还原。",
  );
  await expect(bin.getByRole("button", { name: "确认清空", exact: true })).toBeVisible();
  await bin.locator(".lf-trash-actions").getByRole("button", { name: "取消", exact: true }).click();
  await bin.getByRole("button", { name: "还原全部（2）" }).click();
  await expect(bin.getByText("还原全部 2 项到原位置？")).toBeVisible();
  await bin.locator(".lf-trash-actions").getByRole("button", { name: "取消", exact: true }).click();
  await bin.locator(".vxe-header--column .vxe-cell--checkbox").first().click();
  await bin.getByRole("button", { name: "永久删除选中（2）" }).click();
  await expect(bin.getByRole("alert")).toContainText("永久删除选中的 2 项？删除后无法还原。");
  await expect(bin.getByRole("button", { name: "确认永久删除", exact: true })).toBeVisible();
  await bin.locator(".lf-trash-actions").getByRole("button", { name: "取消", exact: true }).click();
  await bin.getByRole("button", { name: "还原选中（2）" }).click();
  await expect(bin).toBeHidden();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  const restoreRow = center.locator(".task-row").filter({ hasText: "从回收站还原 2 项" });
  await expect(restoreRow).toContainText("已处理 1/2 项");
  items.unshift(first, second);
  restored = true;
  await expect(restoreRow).toContainText("已完成");
  await page.keyboard.press("Escape");
  await expect(names.first()).toHaveText("data.txt");
});
