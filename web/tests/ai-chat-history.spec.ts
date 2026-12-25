import { expect, test } from "@playwright/test";
import { mkdir } from "node:fs/promises";
import type {
  DesktopStorageItem,
  DesktopStorageMutation,
  DesktopStorageSnapshot,
} from "../apps/shell/src/features/localData/types";
import { aiManagementFixture, openAiManagement } from "./helpers/aiManagement";
import { chatImageFixture } from "./helpers/chatImageFixture";
import { json } from "./helpers/session";

test("chat history restores prompt and context from module SQLite after reload", async ({
  page,
}) => {
  const state = await aiManagementFixture(page, "playground");
  await page.goto("/");
  let { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-system-prompt").fill("每次用一句话回答");
  await frame.getByTestId("test-message-input").fill("历史上下文校验：记住蓝色小船");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-answer")).toContainText("普通请求测试成功");
  await frame.getByTestId("sidebar-history-tab").click();
  await expect(
    frame.getByTestId("chat-history-item").filter({ hasText: "历史上下文校验" }),
  ).toBeVisible();
  await page.reload();
  ({ frame } = await openAiManagement(page, "playground"));
  await frame.getByTestId("sidebar-history-tab").click();
  await frame.getByTestId("chat-history-item").filter({ hasText: "历史上下文校验" }).click();
  await expect(frame.getByTestId("test-answer")).toContainText("普通请求测试成功");
  await frame.getByTestId("sidebar-config-tab").click();
  await expect(frame.getByTestId("test-system-prompt")).toHaveValue("每次用一句话回答");
  await frame.getByTestId("test-message-input").fill("继续刚才的讨论");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-answer")).toHaveCount(2);
  const last = state.writes.filter((row) => row.path.endsWith("/completions")).at(-1)!;
  expect(last.body.messages).toEqual([
    { role: "System", parts: [{ type: "text", text: "每次用一句话回答" }] },
    { role: "User", parts: [{ type: "text", text: "历史上下文校验：记住蓝色小船" }] },
    { role: "Assistant", parts: [{ type: "text", text: "普通请求测试成功" }] },
    { role: "User", parts: [{ type: "text", text: "继续刚才的讨论" }] },
  ]);
});

for (const width of [1360, 1024]) {
  for (const mode of ["light", "dark"] as const) {
    test(`chat history and composer upload layout ${width} ${mode}`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 });
      await aiManagementFixture(page, "playground");
      await page.route("**/api/identity/auth/desktop-preferences", (route) =>
        json(route, {
          themeMode: mode,
          accentColor: "#2674df",
          wallpaperId: "aurora",
          backgroundColor: "#12243b",
          timeZoneId: "Asia/Shanghai",
          shortcutAppIds: [],
          version: 1,
        }),
      );
      await page.goto("/");
      const { frame } = await openAiManagement(page, "playground");
      await expect(frame.locator("html")).toHaveAttribute("data-theme", mode);
      await frame.getByTestId("test-message-input").fill("设计验收：本地会话与图片识别");
      await frame.getByTestId("run-test").click();
      await expect(frame.getByTestId("test-answer")).toBeVisible();
      await frame.getByTestId("sidebar-history-tab").click();
      await expect(frame.getByTestId("chat-history-item")).toBeVisible();
      const fits = await frame.locator("html").evaluate((root) => ({
        horizontal: root.scrollWidth <= innerWidth + 1,
        vertical: root.scrollHeight <= innerHeight + 1,
      }));
      expect(fits).toEqual({ horizontal: true, vertical: true });
      await mkdir("../../.artifacts/ai-video-playback/visual", { recursive: true });
      await page.screenshot({
        path: `../../.artifacts/ai-video-playback/visual/history-${width}-${mode}.png`,
      });
      await frame.getByTestId("chat-image-input").setInputFiles({
        name: "layout.png",
        mimeType: "image/png",
        buffer: chatImageFixture(),
      });
      await expect(frame.getByTestId("chat-image-preview")).toBeVisible();
      await expect(frame.getByTestId("chat-image-remove")).toBeVisible();
      await page.screenshot({
        path: `../../.artifacts/ai-video-playback/visual/upload-${width}-${mode}.png`,
      });
    });
  }
}

test("composer image upload routes to vision and its large attachment survives SQLite reload", async ({
  page,
}) => {
  const state = await aiManagementFixture(page, "playground");
  const image = chatImageFixture();
  expect(image.byteLength).toBeGreaterThan(256 * 1024);
  await page.goto("/");
  let { frame } = await openAiManagement(page, "playground");
  await frame
    .getByTestId("chat-image-input")
    .setInputFiles({ name: "chat-vision.png", mimeType: "image/png", buffer: image });
  await expect(frame.getByTestId("chat-image-preview")).toBeVisible();
  await expect(frame.getByTestId("test-type-vision")).toHaveAttribute("aria-selected", "true");
  await frame.getByTestId("test-message-input").fill("识别这张上传的图片");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-answer")).toContainText("普通请求测试成功");
  const first = state.writes.find((row) => row.path.endsWith("/completions"))!;
  expect(first.body.scene).toBe("ai.test.vision");
  expect(JSON.stringify(first.body.messages)).toContain("data:image/png;base64,");
  await frame.getByTestId("sidebar-history-tab").click();
  await expect(
    frame.getByTestId("chat-history-item").filter({ hasText: "识别这张上传的图片" }),
  ).toBeVisible();
  await page.reload();
  ({ frame } = await openAiManagement(page, "playground"));
  await frame.getByTestId("sidebar-history-tab").click();
  await frame.getByTestId("chat-history-item").filter({ hasText: "识别这张上传的图片" }).click();
  await expect(frame.getByTestId("test-answer")).toContainText("普通请求测试成功");
  await frame.getByTestId("sidebar-config-tab").click();
  await frame.getByTestId("test-message-input").fill("继续描述刚才的图片");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-answer")).toHaveCount(2);
  const last = state.writes.filter((row) => row.path.endsWith("/completions")).at(-1)!;
  expect(JSON.stringify(last.body.messages)).toContain("data:image/png;base64,");
  expect(state.writes.filter((row) => row.path.endsWith("/completions"))).toHaveLength(2);
});

test("module conversation chunks dual-write to server storage and hydrate on login", async ({
  page,
  browser,
}) => {
  await aiManagementFixture(page, "playground");
  const rows = new Map<string, DesktopStorageItem>();
  let updatedAt: string | null = null;
  const snapshot = (): DesktopStorageSnapshot => ({
    entries: [...rows.values()],
    updatedAt,
  });
  const applyMutations = (operations: DesktopStorageMutation[]) => {
    for (const op of operations) {
      if (op.type === "clearAccount") rows.clear();
      else if (op.type === "clearApp") {
        for (const [key, item] of rows) if (item.appId === op.appId) rows.delete(key);
      } else if (op.type === "remove") {
        rows.delete(`${op.appId}\u0000${op.key}`);
      } else if (op.type === "set") {
        const mapKey = `${op.appId}\u0000${op.key}`;
        const prev = rows.get(mapKey);
        rows.set(mapKey, {
          appId: op.appId,
          key: op.key,
          value: op.value,
          revision: (prev?.revision ?? 0) + 1,
          expiresAt: op.expiresAt ?? null,
        });
      }
    }
    updatedAt = new Date().toISOString();
    return { applied: operations.length, updatedAt };
  };
  await page.route("**/api/identity/auth/desktop-storage/mutate?**", (route) => {
    const body = route.request().postDataJSON() as { operations: DesktopStorageMutation[] };
    return json(route, applyMutations(body.operations));
  });
  await page.route("**/api/identity/auth/desktop-storage?**", (route) => json(route, snapshot()));
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("chat-image-input").setInputFiles({
    name: "backup.png",
    mimeType: "image/png",
    buffer: chatImageFixture(),
  });
  await frame.getByTestId("test-message-input").fill("备份迁移图片会话");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-answer")).toBeVisible();
  await frame.getByTestId("sidebar-history-tab").click();
  await expect(frame.getByTestId("chat-history-item")).toBeVisible();
  await expect
    .poll(() => [...rows.values()].filter((entry) => entry.appId === "ai-playground").length)
    .toBeGreaterThan(3);
  const entries = [...rows.values()].filter((entry) => entry.appId === "ai-playground");
  expect(JSON.stringify(entries)).toContain("data:image/png;base64,");
  const context = await browser.newContext({
    baseURL: new URL(page.url()).origin,
    viewport: { width: 1440, height: 900 },
  });
  try {
    const other = await context.newPage();
    const restored = await aiManagementFixture(other, "playground");
    await other.route("**/api/identity/auth/desktop-storage?**", (route) =>
      json(route, snapshot()),
    );
    await other.goto("/");
    const { frame: restoredFrame } = await openAiManagement(other, "playground");
    await restoredFrame.getByTestId("sidebar-history-tab").click();
    await restoredFrame
      .getByTestId("chat-history-item")
      .filter({ hasText: "备份迁移图片会话" })
      .click();
    await expect(restoredFrame.getByTestId("test-answer")).toBeVisible();
    await restoredFrame.getByTestId("test-message-input").fill("继续说明原图");
    await restoredFrame.getByTestId("run-test").click();
    await expect(restoredFrame.getByTestId("test-answer")).toHaveCount(2);
    const request = restored.writes.find((row) => row.path.endsWith("/completions"))!;
    expect(JSON.stringify(request.body.messages)).toContain("data:image/png;base64,");
  } finally {
    await context.close();
  }
});
