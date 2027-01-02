import { expect, test } from "@playwright/test";
import { modulePort } from "./helpers/session";

for (const width of [1320, 920]) {
  test("MistyBerry Ladder layout and shared selection " + width, async ({ page }, testInfo) => {
    test.setTimeout(60000);
    await page.setViewportSize({ width, height: width === 920 ? 600 : 860 });
    const errors: string[] = [];
    page.on("pageerror", (e) => {
      errors.push(e.message);
    });
    await page.goto("http://127.0.0.1:" + modulePort(5894) + "/");
    await expect(page.getByText("网络速率", { exact: true })).toBeVisible();
    await expect(page.getByText("Google Chrome", { exact: true }).first()).toBeVisible();
    await expect(page.locator(".bar")).toBeInViewport();
    await expect(page.locator(".speed .legend").first()).not.toContainText("下载 0 B/s");
    await page.screenshot({ path: testInfo.outputPath("overview.png") });
    await page.getByRole("button", { name: "应用分流", exact: true }).click();
    await page
      .getByRole("button", { name: /Firefox/ })
      .first()
      .click();
    await expect(page.locator(".inspector h2")).toHaveText("Firefox");
    await page.screenshot({ path: testInfo.outputPath("list.png") });
    await page.getByRole("button", { name: "流向图" }).click();
    await expect(page.locator(".map path[vector-effect]")).toHaveCount(6);
    await expect(page.locator(".flow-footer strong")).toHaveText("Firefox");
    await page.screenshot({ path: testInfo.outputPath("flow.png") });
    await page.locator("html").evaluate((el) => el.setAttribute("data-theme", "dark"));
    await page.getByRole("button", { name: "切换到配置关系" }).click();
    await expect(page.locator(".flow-footer strong")).toHaveText("Firefox");
    await page.screenshot({ path: testInfo.outputPath("flow-dark.png") });
    await page.getByRole("button", { name: "更改出口" }).click();
    await page.locator("dialog[open] select").selectOption("DIRECT");
    await page.getByRole("button", { name: "保存", exact: true }).click();
    await expect(page.locator("dialog[open]")).not.toBeVisible();
    await page.getByRole("button", { name: "刷新", exact: true }).click();
    await page.getByRole("button", { name: "列表", exact: true }).click();
    await expect(page.locator(".route-detail")).toContainText("直连");
    await expect(page.locator(".route-detail")).toContainText("东京 01");
    await page.getByRole("button", { name: "代理节点", exact: true }).click();
    await expect(
      page.locator(".grid-wrap").getByText("香港 03", { exact: true }).first(),
    ).toBeVisible();
    await page.getByRole("button", { name: "设置", exact: true }).click();
    await page.getByRole("button", { name: "网络设置" }).click();
    await expect(page.getByLabel("同步 GNOME 系统代理")).not.toBeChecked();
    await expect(page.getByPlaceholder("192.168.1.0/24")).toBeInViewport();
    await page.getByRole("button", { name: "取消", exact: true }).click();
    expect(errors).toEqual([]);
  });
}
test("MistyBerry Ladder draft editing, DNS and offline result panels", async ({ page }, testInfo) => {
  await page.goto("http://127.0.0.1:" + modulePort(5894) + "/");
  const errors: string[] = [];
  page.on("pageerror", (e) => errors.push(e.message));
  const click = async (name: string) =>
    page.getByRole("button", { name, exact: true }).first().click();
  await click("规则集");
  await click("新建规则集");
  await page.locator("dialog input[maxlength='80']").fill("开发域名");
  await page.locator("dialog textarea").fill("+.example.org");
  await click("保存");
  await expect(page.locator(".grid-wrap")).toContainText("开发域名");
  await click("分流策略");
  await click("添加策略");
  await page.getByLabel("策略名称").fill("例外");
  await page.getByLabel("条件字段").selectOption("RULE-SET");
  await page.locator("dialog select[aria-label='规则集']").selectOption({ label: "开发域名" });
  await click("保存");
  await expect(page.locator(".grid-wrap")).toContainText("例外");
  await click("选择预设");
  await page.getByLabel("基础预设").selectOption({ label: "严格白名单" });
  await click("保存");
  await expect(page.locator(".subbar")).toContainText("拒绝连接");
  await page.screenshot({ path: testInfo.outputPath("policy.png") });
  await click("DNS 管理");
  await click("配置 DNS");
  await page.locator("dialog textarea").first().fill("https://dns.example/dns-query");
  await click("保存");
  await page.getByLabel("测试域名").fill("example.org");
  await click("离线预览");
  await expect(page.locator(".dns-check")).toContainText("dns.example");
  await page.screenshot({ path: testInfo.outputPath("dns.png") });
  await click("分流测试");
  await page.getByPlaceholder("api.github.com").fill("example.org");
  await click("开始测试");
  await expect(page.locator(".decision")).toContainText("拒绝连接");
  await click("刷新");
  await expect(page.getByRole("button", { name: "开始测试", exact: true })).toBeEnabled();
  await expect(page.locator(".decision")).toContainText("拒绝连接");
  await page.screenshot({ path: testInfo.outputPath("test.png") });
  await page.getByPlaceholder("api.github.com").fill("second.example.org");
  await expect(page.locator(".decision")).toHaveCount(0);
  expect(errors).toEqual([]);
});

test("MistyBerry Ladder layout shows skipped subscription nodes after import and refresh", async ({
  page,
}, testInfo) => {
  await page.setViewportSize({ width: 920, height: 600 });
  await page.goto("http://127.0.0.1:" + modulePort(5894) + "/");
  const click = async (name: string) =>
    page.getByRole("button", { name, exact: true }).first().click();
  await click("订阅");
  await click("添加订阅");
  await page.getByLabel("订阅名称").fill("测试订阅");
  await page.getByLabel("HTTPS 订阅地址").fill("https://example.invalid/nodes");
  await click("保存");
  const report = page.getByRole("dialog", { name: "订阅导入结果" });
  await expect(report).toContainText("已导入 1 个节点，跳过 2 个");
  await expect(report).toContainText("东京测试节点");
  await expect(report).toContainText("Reality");
  await expect(report).toContainText("分享链接第 3 行");
  await expect(report).toContainText("SS 编码无效");
  await page.screenshot({ path: testInfo.outputPath("subscription-report.png") });
  await click("知道了");
  await click("刷新");
  await click("跳过 2 个");
  await expect(report).toContainText("东京测试节点");
  await click("知道了");
  await click("更新");
  await expect(report).toContainText("已导入 1 个节点，跳过 2 个");
});

test("MistyBerry Ladder layout identifies VLESS Reality nodes", async ({ page }) => {
  await page.goto("http://127.0.0.1:" + modulePort(5894) + "/");
  await page.getByRole("button", { name: "代理节点", exact: true }).click();
  await expect(page.locator(".grid-wrap")).toContainText("VLESS + REALITY · node0.example.org");
  await expect(page.locator(".grid-wrap")).toContainText("ss · node1.example.org");
});
