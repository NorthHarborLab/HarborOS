import { expect, test, type Page } from "@playwright/test";
import { openAiWindow } from "./helpers/aiSystem";
import { json } from "./helpers/session";

const platforms = ["codex", "agy", "opencode", "deepseek-harness", "cursor"];

async function setup(page: Page, english = false) {
  const frame = await openAiWindow(page, true, true, true, false, english);
  let profile = { schema: 1, skills: [], mcp: [] };
  let version = "1",
    applied = false;
  const engines = platforms.map((id) => ({
    id,
    features: ["resume", "workspace", "cleanroom", "hooks.read"],
    protocol: id === "codex" ? "app-server" : "acp",
    skills: "." + id + "/skills",
    mcp: id === "codex" ? ".codex/config.toml" : "." + id + "/mcp.json",
  }));
  await page.route("**/api/apps/ai-settings/management**", async (route) => {
    const request = route.request();
    const action = new URL(request.url()).pathname.split("/").at(-1);
    if (action !== "management") {
      const data = request.postDataJSON();
      expect(data.version).toBe(version);
      if (action === "save") {
        profile = data.profile;
        version += "1";
      } else if (action === "plan") {
        return json(route, {
          reviewId: "once",
          inventory: { skills: [], mcp: { codex: applied ? ["docs"] : ["old-server"], agy: [] } },
          changes: applied ? [] : [{ file: "/home/test/.codex/config.toml", action: "update" }],
        });
      } else if (action === "apply") {
        expect(data.reviewId).toBe("once");
        expect(applied).toBe(false);
        applied = true;
        return json(route, { applied });
      }
    }
    return json(route, { profile, version, canWrite: !english, engines });
  });
  await page.route("**/api/system/ai/cli/engines/*/discover**", (route) =>
    json(route, {
      loginRequired: true,
      commands: [],
      models: [],
      warnings: [],
      quotas: [],
      modes: [],
    }),
  );
  return { frame, profile: () => profile };
}

test("AI 配置保存平台变体及 MCP，审核撤回项后仅提交一次", async ({ page }) => {
  const { frame, profile } = await setup(page);
  await frame.getByRole("tab", { name: "引擎管理" }).click();
  await expect(frame.getByTestId("engine-codex")).toContainText("app-server");
  for (const id of platforms.slice(2))
    await expect(frame.getByTestId("engine-" + id)).toContainText("acp");
  await frame.getByRole("tab", { name: "Skill 中心" }).click();
  await frame.getByRole("button", { name: "新建技能" }).click();
  await expect(frame.locator(".runtime-targets input:checked")).toHaveCount(0);
  for (const platform of platforms) {
    await frame.locator('.runtime-targets input[value="' + platform + '"]').check();
  }
  await frame.locator('[name="resourceName"]').fill("review");
  await frame.locator('[name="description"]').fill("Review files");
  await frame.locator('[name="body"]').fill("Base");
  await frame.getByText(/使用 Antigravity.*专用正文/).click();
  await frame.locator('[name="variant-agy"]').fill("Alternate");
  await frame.getByRole("button", { name: "保存清单" }).click();
  await expect(frame.getByText("Review files", { exact: true })).toBeVisible();
  expect(profile().skills).toMatchObject([{ targets: platforms, variants: { agy: "Alternate" } }]);
  await frame.getByRole("tab", { name: "MCP 中心" }).click();
  await frame.getByRole("button", { name: "新增服务" }).click();
  await expect(frame.locator(".runtime-targets input:checked")).toHaveCount(0);
  for (const platform of platforms) {
    await frame.locator('.runtime-targets input[value="' + platform + '"]').check();
  }
  await frame.locator('[name="resourceName"]').fill("docs");
  await frame.locator('[name="url"]').fill("https://example.invalid/mcp?x=1");
  await frame.getByRole("button", { name: "保存清单" }).click();
  await expect(frame.getByText(/请使用 HTTPS/)).toBeVisible();
  await frame.locator('[name="url"]').fill("https://example.invalid/mcp");
  await frame.getByRole("button", { name: "保存清单" }).click();
  await expect(frame.getByText("https://example.invalid/mcp", { exact: true })).toBeVisible();
  expect(profile().mcp).toMatchObject([{ targets: platforms, name: "docs" }]);
  await frame.getByRole("tab", { name: "跨平台同步" }).click();
  await expect(frame.getByText(/old-server/).filter({ visible: true })).toBeVisible();
  await frame.getByRole("button", { name: "应用同步" }).click();
  await frame.getByRole("dialog").getByRole("button", { name: "应用同步" }).click();
  await expect(frame.getByText("清单和本机文件一致")).toBeVisible();
  await frame.getByRole("tab", { name: "认证管理" }).click();
  for (const cmd of ["opencode auth login", "dsh web", "cursor-agent login"]) {
    await expect(frame.getByText(cmd, { exact: true })).toBeVisible();
  }
  await expect(frame.getByText("agy login --no-browser", { exact: true })).toBeVisible();
  expect(await page.pageErrors()).toEqual([]);
});

test("AI 配置英文深色界面中只读用户不能更改清单", async ({ page }) => {
  const { frame } = await setup(page, true);
  await frame.getByRole("tab", { name: "MCP servers" }).click();
  await expect(frame.getByText(/Read-only/)).toBeVisible();
  await expect(frame.getByRole("button", { name: "Add server" })).toBeDisabled();
  expect(await page.pageErrors()).toEqual([]);
});

test("AI 配置最小窗口在预览过期后保留清单并可重新审核", async ({ page }) => {
  const { frame } = await setup(page);
  await page.locator('.desktop-window[aria-label="AI 配置"]').evaluate((element) => {
    element.style.setProperty("width", "820px", "important");
    element.style.setProperty("height", "520px", "important");
  });
  await page.route(
    "**/api/apps/ai-settings/management/apply",
    (route) => json(route, { code: "review_expired", message: "预览已过期" }, 409),
    { times: 1 },
  );
  await frame.getByRole("tab", { name: "跨平台同步" }).click();
  const pane = frame.getByTestId("runtime-sync");
  await expect(pane).toBeVisible();
  expect(await pane.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true);
  await frame.getByRole("button", { name: "应用同步" }).click();
  await frame.getByRole("dialog").getByRole("button", { name: "应用同步" }).click();
  await expect(frame.getByText("预览已过期")).toBeVisible();
  await expect(frame.getByRole("button", { name: "应用同步" })).toHaveCount(0);
  await frame.getByRole("button", { name: "重新预览" }).click();
  await expect(frame.getByRole("button", { name: "应用同步" })).toBeEnabled();
  await frame.getByRole("tab", { name: "引擎管理" }).click();
  await frame.getByTestId("engine-codex").getByRole("button", { name: "配置引擎" }).click();
  await expect(frame.getByTestId("selected-cli-pane")).toBeVisible();
  expect(await page.pageErrors()).toEqual([]);
});

test("capture MistyBerry AI configuration screenshots", async ({ page }, info) => {
  test.skip(!process.env.MISTYBERRY_BRAND_SCREENSHOTS);
  const { frame } = await setup(page);
  await frame.getByRole("tab", { name: "引擎管理" }).click();
  await expect(frame.getByTestId("engine-codex")).toBeVisible();
  await page.screenshot({ animations: "disabled", path: info.outputPath("ai-settings-engines.png") });
  await frame.getByRole("tab", { name: "跨平台同步" }).click();
  await expect(frame.getByText(/old-server/).filter({ visible: true })).toBeVisible();
  await frame.getByRole("button", { name: "应用同步" }).click();
  await expect(frame.getByRole("dialog")).toBeVisible();
  await page.screenshot({ animations: "disabled", path: info.outputPath("ai-settings-sync.png") });
});
