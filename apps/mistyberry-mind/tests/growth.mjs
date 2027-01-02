import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const { chromium } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const { createServer } = createRequire(new URL("../web/package.json", import.meta.url))("vite");
const root = fileURLToPath(new URL("../web/", import.meta.url));
const server = await createServer({
  root,
  server: { host: "127.0.0.1", port: 0, hmr: false, watch: null },
});
let browser;

async function check(locale, theme, width) {
  const page = await browser.newPage({ viewport: { width, height: 720 } });
  page.setDefaultTimeout(6500);
  const errors = [];
  page.on("pageerror", (e) => errors.push(e.message));
  await page.goto(server.resolvedUrls.local[0] + "?theme=" + theme + "&locale=" + locale);
  const panel = page.locator(".growth");
  const button = (name, target = panel) => target.getByRole("button", { name });
  const confirm = () => button(/^(确认|Confirm)$/, page.getByRole("alertdialog")).click();
  await page.getByRole("tab", { name: /成长与资料|Growth & library/ }).click();
  await panel.locator("table").waitFor();
  const fits = async () =>
    assert.ok(await panel.evaluate((e) => e.scrollWidth <= e.clientWidth + 1));
  await fits();
  await panel.locator("summary").first().click();
  await button(/已采纳|Helpful/).click();
  await confirm();
  await panel.locator(".curves").waitFor();
  await button(/个人档案|^Library$/).click();
  await panel
    .locator('input[type="file"]')
    .setInputFiles({
      name: "demo.txt",
      mimeType: "text/plain",
      buffer: Buffer.from("2026-02-03 test\nsecret"),
    });
  await panel.locator("blockquote").waitFor();
  await panel.locator("textarea").fill("corrected");
  await button(/^保存$|^Save$/).click();
  await confirm();
  await panel.locator("article summary").click();
  assert.ok((await panel.locator("article").innerText()).includes("corrected"));
  assert.ok(!(await panel.innerText()).includes("secret"));
  await fits();
  await button(/闲时整理|Idle work/).click();
  await panel.locator("select").first().selectOption({ label: "2" });
  await button(/设置每日上限|Set daily cap/).click();
  await confirm();
  await panel
    .getByText(/0 \/ 1/)
    .first()
    .waitFor();
  await button(/提醒审批|Reminder review/).click();
  await panel.locator("textarea").fill("debugging");
  await button(/提议暂停|Propose a/).click();
  await confirm();
  assert.ok(await button(/批准暂停|Approve pause/).isDisabled());
  await button(/^拒绝$|^Reject$/).click();
  await confirm();
  await panel
    .getByText(/已拒绝|Rejected/)
    .first()
    .waitFor();
  await fits();
  assert.deepEqual(errors, []);
  console.log(locale, theme, width, "passed");
  await page.close();
}
try {
  await server.listen();
  browser = await chromium.launch({
    executablePath: process.env.MISTYBERRY_TEST_CHROME ?? "/opt/google/chrome/chrome",
  });
  await check("en-US", "light", 640);
  await check("zh-CN", "dark", 1248);
} finally {
  await browser?.close();
  await server.close();
}
