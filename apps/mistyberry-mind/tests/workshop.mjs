import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { fileURLToPath, pathToFileURL } from "node:url";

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
  const panel = page.locator(".workshop");
  const button = (name, target = panel) => target.getByRole("button", { name });
  const confirm = () => button(/^(确认|Confirm)$/, page.getByRole("alertdialog")).click();
  const enter = () => page.getByRole("tab", { name: /决策工作台|Decision desk/ }).click();
  await enter();
  await panel.locator("textarea").first().fill("A or B");
  await button(/人工核对|Manual review/).click();
  await panel.locator("h3").waitFor();
  await panel.getByLabel("default-chat").check();
  await button(/开始审议|Review now/).click();
  await confirm();
  await panel.getByText(/单渠道审阅|Single model/).waitFor();
  await button(/微应用|Micro apps/).click();
  const generate = button(/生成并审阅|Generate and review/);
  assert.ok(await generate.isDisabled());
  await panel.locator("textarea").fill("Test\nItem");
  await generate.click();
  await confirm();
  await panel.locator("summary").first().click();
  await panel.locator("pre").first().waitFor();
  await button(/恢复与传承|Recovery & legacy/).click();
  await button(/前往记忆|Open memories/).click();
  await button(/新增记忆|Add Memory/, page).click();
  await page.locator(".memory-form input[type=text]").fill("fixture");
  await page.locator(".memory-form textarea").fill("sample");
  await page.locator(".form-modal-form button[type=submit]:visible").click();
  await button(/解锁|Unlock/, page.locator(".memory-page article")).click();
  await button(/^(锁定|Lock)$/, page.locator(".memory-page article")).waitFor();
  await enter();
  await button(/恢复与传承|Recovery & legacy/).click();
  await panel.locator(".options input").check();
  await button(/安排闲时演练|Schedule idle drill/).click();
  await confirm();
  await panel.getByText(/等待空闲|Waiting for idle/).waitFor();
  await button(/撤销或清除记录|Cancel or clear/).click();
  await confirm();
  await panel.getByText(/尚无记录|No drill recorded/).waitFor();
  await panel.getByLabel(/指定传承|Legacy copy/).check();
  await panel.locator(".options input").check();
  await panel.locator("input[type=text]").fill("family");
  const download = button(/下载明文清单|Download plaintext selection/);
  assert.ok(await download.isDisabled());
  await panel.getByLabel(/我明确允许|I authorize/).check();
  assert.ok(await download.isEnabled());
  await panel.locator("input[type=text]").fill("another");
  assert.ok(await download.isDisabled());
  assert.ok(await panel.evaluate((el) => el.scrollWidth <= el.clientWidth + 1));
  assert.deepEqual(errors, []);
  await page.close();
  console.log("workshop", locale, theme, width, "passed");
}

try {
  await server.listen();
  browser = await chromium.launch({
    executablePath: process.env.MISTYBERRY_TEST_CHROME ?? "/opt/google/chrome/chrome",
  });
  await check("en-US", "light", 640);
  await check("zh-CN", "dark", 1248);
  if (process.env.MISTYBERRY_MIND_VERIFIED_CANDIDATES) {
    const page = await browser.newPage({ offline: true });
    await page.goto(
      pathToFileURL(process.env.MISTYBERRY_MIND_VERIFIED_CANDIDATES + "/candidate-1/web/index.html")
        .href,
    );
    assert.equal(await page.locator("input").count(), 2);
    await page.getByLabel("<input>").check();
    assert.equal(await page.locator("output").innerText(), "1 / 2");
    await page.reload();
    assert.equal(await page.locator("output").innerText(), "0 / 2");
    console.log("offline approved candidate passed");
  }
} finally {
  await browser?.close();
  await server.close();
}
