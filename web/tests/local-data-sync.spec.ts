import { expect, test, type Page } from "@playwright/test";
import type {
  DesktopStorageItem,
  DesktopStorageMutation,
  DesktopStorageSnapshot,
} from "../apps/shell/src/features/localData/types";
import { installSession, json, primary } from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

interface MockStorageState {
  rows: Map<string, DesktopStorageItem>;
  updatedAt: string | null;
}

function createState(): MockStorageState {
  return { rows: new Map(), updatedAt: null };
}

function snapshotOf(state: MockStorageState): DesktopStorageSnapshot {
  return { entries: [...state.rows.values()], updatedAt: state.updatedAt };
}

async function prepare(page: Page, state: MockStorageState) {
  await installSession(page);
  await page.route("**/api/identity/auth/desktop-storage/mutate?**", (route) => {
    const body = route.request().postDataJSON() as { operations: DesktopStorageMutation[] };
    for (const op of body.operations) {
      if (op.type === "clearAccount") {
        state.rows.clear();
      } else if (op.type === "clearApp") {
        for (const [key, item] of state.rows) {
          if (item.appId === op.appId) state.rows.delete(key);
        }
      } else if (op.type === "remove") {
        state.rows.delete(`${op.appId}\u0000${op.key}`);
      } else if (op.type === "set") {
        const mapKey = `${op.appId}\u0000${op.key}`;
        const prev = state.rows.get(mapKey);
        state.rows.set(mapKey, {
          appId: op.appId,
          key: op.key,
          value: op.value,
          revision: (prev?.revision ?? 0) + 1,
          expiresAt: op.expiresAt ?? null,
        });
      }
    }
    state.updatedAt = new Date().toISOString();
    return json(route, { applied: body.operations.length, updatedAt: state.updatedAt });
  });
  await page.route("**/api/identity/auth/desktop-storage?**", (route) =>
    json(route, snapshotOf(state)),
  );
}

async function openStorageDialog(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "应用数据", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "应用数据与本地缓存", exact: true });
  await expect(dialog).toBeVisible();
  return dialog;
}

async function openMemos(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "备忘列表" }).click();
  return page.getByRole("region", { name: "备忘列表", exact: true });
}

async function createMemo(page: Page, title: string) {
  const win = await openMemos(page);
  await win.getByRole("button", { name: "新建备忘", exact: true }).click();
  const editor = page.getByRole("dialog", { name: "新建备忘", exact: true });
  await editor.getByPlaceholder("要记录什么？").fill(title);
  await editor.getByPlaceholder("补充详细内容（可选）").fill("跨浏览器保存的个人内容");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(win.getByText(title, { exact: true })).toBeVisible();
}

test("dual-writes memos immediately, hydrates on another browser login, and isolates accounts", async ({
  page,
  browser,
}) => {
  const state = createState();
  await prepare(page, state);
  await page.goto("/");
  await createMemo(page, "跨浏览器实时双写备忘");

  await expect
    .poll(() => [...state.rows.values()].some((entry) => entry.appId === "builtin-memos"))
    .toBe(true);
  expect([...state.rows.values()].every((entry) => entry.key !== "permissions")).toBe(true);

  const otherContext = await browser.newContext({ viewport: { width: 1440, height: 1024 } });
  try {
    const other = await otherContext.newPage();
    await prepare(other, state);
    await other.goto("http://127.0.0.1:5680/");
    await expect(
      (await openMemos(other)).getByText("跨浏览器实时双写备忘", { exact: true }),
    ).toBeVisible();

    await installSession(other, { ...primary, id: "another-data-owner", username: "other-owner" });
    await other.route("**/api/identity/auth/desktop-storage?**", (route) =>
      json(route, { entries: [], updatedAt: null }),
    );
    await other.reload();
    await expect((await openMemos(other)).getByText("还没有备忘", { exact: true })).toBeVisible();
  } finally {
    await otherContext.close();
  }
});

test("storage cache dialog rebuilds local cache from server and supports dual-side clear", async ({
  page,
}) => {
  const state = createState();
  await prepare(page, state);
  await page.goto("/");
  await createMemo(page, "缓存重建保留的备忘");
  await expect
    .poll(() => [...state.rows.values()].some((entry) => entry.appId === "builtin-memos"))
    .toBe(true);

  let dialog = await openStorageDialog(page);
  await dialog.getByRole("button", { name: "重建本地缓存库", exact: true }).click();
  await chooseDesktopMessage(page, "重建", "重建本地缓存库");
  await expect(dialog).not.toBeVisible();
  await expect(page.locator(".desktop-grid")).toBeVisible();
  await expect(
    (await openMemos(page)).getByText("缓存重建保留的备忘", { exact: true }),
  ).toBeVisible();

  dialog = await openStorageDialog(page);
  await dialog.getByRole("button", { name: "清空全部应用数据", exact: true }).click();
  await chooseDesktopMessage(page, "全部清空", "清空全部应用数据");
  await expect
    .poll(() => [...state.rows.values()].filter((entry) => entry.appId !== "__desktop__").length)
    .toBe(0);
  await expect
    .poll(() =>
      [...state.rows.values()].every((entry) =>
        ["preferences", "workspace:v1"].includes(entry.key),
      ),
    )
    .toBe(true);
  await dialog.getByRole("button", { name: "关闭", exact: true }).first().click();
  await expect((await openMemos(page)).getByText("还没有备忘", { exact: true })).toBeVisible();
});
