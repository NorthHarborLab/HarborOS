import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const { chromium } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const { createServer } = createRequire(new URL("../web/package.json", import.meta.url))("vite");
const root = fileURLToPath(new URL("../web/", import.meta.url));
const server = await createServer({ root, server: { host: "127.0.0.1", port: 0 } });
let browser;

async function checkChat(theme, width, reducedMotion) {
  const page = await browser.newPage({ viewport: { width, height: 620 }, reducedMotion });
  const errors = [];
  page.on("pageerror", (error) => errors.push(error.message));
  // Exercise the real stream consumer with a multi-screen reply, without an AI account.
  await page.route("**/src/previewMock.ts*", async (route) => {
    if (route.request().url().endsWith("?original")) return route.continue();
    await route.fulfill({
      contentType: "application/javascript",
      body: `
        export { createMindPreviewBackend } from "/src/previewMock.ts?original";
        export async function* previewFrames(text, run) {
          const result = await run();
          const line = result.assistantTurn.content + "\\n";
          result.assistantTurn.content = line.repeat(32);
          for (let i = 1; i <= 32; i++) {
            yield { type: "delta", deltaText: line };
            if (i === 16 || i === 17 || i === 32) {
              await new Promise(resolve => {
                window.resumeReply = { line: i, resolve };
              });
            } else {
              await new Promise(resolve => requestAnimationFrame(resolve));
            }
          }
          yield { type: "done", result };
        }`,
    });
  });
  await page.goto(server.resolvedUrls.local[0] + "?theme=" + theme);
  const chat = page.getByTestId("mind-chat-scroll");
  const input = page.getByTestId("mind-text-input");
  const wave = page.locator(".mind-wave");
  await chat.locator(".mind-turn-actions").first().waitFor();
  const browserControl = page.locator(".browser-control");
  await browserControl.locator("button").first().click();
  const targets = browserControl.locator("select");
  await targets.selectOption({index:1});
  assert.equal(await browserControl.locator(".browser-targets button").count(),4);
  await browserControl.getByRole("button", {name:/读取此页|Read page/}).click();
  await browserControl.getByText("MistyBerry · Connect").waitFor({timeout:5000});
  await targets.selectOption({index:2});
  assert.equal(await browserControl.locator("p").count(),0);
  await browserControl.getByRole("button",{name:/向下滚动|Scroll down/}).click();
  await browserControl.getByRole("button",{name:/读取此页|Read page/}).click();
  await browserControl.getByText("MistyBerry · Connect").waitFor({timeout:5000});
  const rect = await browserControl.locator(".browser-targets").boundingBox();
  assert.ok(rect.x >= 0 && rect.y >= 0 && rect.x + rect.width <= width);
  if (process.env.MISTYBERRY_BROWSER_QA_DIR)
    await page.screenshot({path:process.env.MISTYBERRY_BROWSER_QA_DIR+"/picker-"+theme+".png"});
  await browserControl.getByRole("button",{name:/关闭|Close/,exact:true}).click();
  await browserControl.locator(".browser-targets").waitFor({state:"detached"});
  const gap = () => chat.evaluate((el) => el.scrollHeight - el.clientHeight - el.scrollTop);
  const settle = () =>
    page.evaluate(
      () =>
        new Promise((resolve) =>
          requestAnimationFrame(() => requestAnimationFrame(() => resolve(true))),
        ),
    );
  // Don't let another delta change scrollHeight between layout and measurement.
  async function checkLine(line) {
    await page.waitForFunction((n) => window.resumeReply?.line === n, line);
    await settle();
    assert.equal(await chat.locator(".writing").count(), 1);
    assert.ok(Math.abs(await gap()) <= 2, `not at bottom on line ${line}`);
  }
  const resume = () =>
    page.evaluate(() => {
      const { resolve } = window.resumeReply;
      delete window.resumeReply;
      resolve();
    });
  await input.fill("请逐行回复");
  await input.press("Enter");
  await checkLine(16);
  assert.ok(await chat.evaluate((el) => el.scrollTop > 0), "test needs overflowing content");
  await chat.evaluate((el) => {
    el.scrollTop = 0;
  });
  await settle();
  await resume();
  await checkLine(17);
  await resume();
  await checkLine(32);
  await resume();
  await chat.locator(".mind-turn-item:last-child .mind-turn-actions").waitFor();
  await chat.locator(".writing").waitFor({ state: "detached" });
  await settle();
  assert.ok(Math.abs(await gap()) <= 2, "final actions below viewport");
  await page.setViewportSize({ width: width - 100, height: 490 });
  await settle();
  assert.ok(Math.abs(await gap()) <= 2, "lost bottom on resize");
  assert.equal(await wave.count(), 1);
  const fixed = await wave.boundingBox();
  assert.ok(fixed && fixed.height > 0);
  await chat.evaluate((el) => {
    el.scrollTop = 0;
  });
  await settle();
  assert.ok((await gap()) > 160, "cannot browse history");
  assert.deepEqual(await wave.boundingBox(), fixed, "wave moved with messages");
  if (width > 900) {
    await page
      .getByText(/^(运行记录|Activity)$/)
      .first()
      .click();
    await page.locator(".records .signals svg").first().waitFor({ timeout: 5000 });
    await page.locator(".records textarea").fill("依赖检查");
    const draft = page.getByRole("button", { name: /生成草稿|Create draft/ });
    assert.ok(await draft.isDisabled());
    await page.getByRole("button", { name: /拆成依赖步骤|Split into dependent steps/ }).click();
    const steps = (await page.locator(".records textarea").inputValue()).split("\n");
    assert.equal(steps.length, 3);
    assert.equal(steps[1], "依赖检查");
    assert.equal(await page.locator(".records form select option").count(), 5);
    await page.locator(".records form input.mind-select").fill("sample");
    assert.ok(await draft.isEnabled());
    await page
      .locator(".records section")
      .first()
      .getByRole("button", { name: /离线|Offline/ })
      .click();
  } else {
    await input.fill("继续");
    await input.press("Enter");
  }
  await checkLine(16);
  assert.deepEqual(errors, []);
  await page.close();
  console.log(theme, width, reducedMotion, "passed");
}

async function checkMemory(theme, width, locale) {
  const page = await browser.newPage({ viewport: { width, height: 680 } });
  page.setDefaultTimeout(5000);
  const errors = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await page.goto(server.resolvedUrls.local[0] + "?theme=" + theme + "&locale=" + locale);
  const tab = (name) => page.getByRole("tab", { name }).click();
  const button = (name, scope = page) => scope.getByRole("button", { name });
  const confirm = () => button(/^(确认|Confirm)$/, page.getByRole("alertdialog")).click();
  const cards = page.locator(".memory-page article");
  const submit = page.locator(".form-modal-form button[type=submit]:visible");
  const choose = async (project) => {
    await page.locator(".mind-project").click();
    const input = page.getByTestId("project-name");
    await input.fill("invalid name");
    const modal = page.locator(".form-modal[open]");
    assert.ok(await button(locale === "en-US" ? "Cancel" : "取消", modal).isVisible());
    assert.ok(await button(locale === "en-US" ? "Close" : "关闭", modal).isVisible());
    assert.ok(await submit.isDisabled());
    await input.fill(project);
    await submit.click();
    await input.waitFor({ state: "hidden" });
  };
  const add = async (content) => {
    await button(/新增记忆|Add Memory/).click();
    await page.locator(".memory-form input[type=text]").fill("language");
    await page.locator(".memory-form textarea").fill(content);
    await submit.click();
    await cards.filter({ hasText: content }).first().waitFor();
  };
  await choose("项目-A");
  const input = page.getByTestId("mind-text-input");
  await input.fill("Only in A");
  await input.press("Enter");
  await page.locator(".mind-turn-item:last-child .mind-turn-actions").waitFor();
  await tab(/^(记忆库|Memory)$/);
  await add("中文");
  await add("English");
  assert.equal(await cards.count(), 2);
  const accept = button(/确认采用|Accept/);
  assert.ok(await accept.isDisabled(), "locked memory cannot be overwritten");
  await button(/解锁|Unlock/).click();
  await accept.click();
  await confirm();
  await page.locator(".memory-page [data-status=pending]").waitFor({ state: "detached" });
  assert.equal(await cards.count(), 1);
  assert.equal(await cards.locator(".memory-content").textContent(), "English");
  await button(/纠错|Correct/).click();
  const body = page.locator(".memory-form textarea");
  await body.fill("French");
  assert.ok(
    await body.evaluate((el) => el.clientWidth >= 400),
    "the editor must not collapse to content width",
  );
  await submit.click();
  await cards.filter({ hasText: "French" }).waitFor();
  assert.ok(
    await page.locator(".memory-page").evaluate((el) => el.scrollWidth <= el.clientWidth + 1),
  );
  await choose("项目-B");
  assert.equal(await cards.count(), 0);
  await add("中文");
  await choose("项目-A");
  await cards.filter({ hasText: "French" }).waitFor();
  assert.equal(await cards.count(), 1);
  await button(/遗忘|Forget/, cards).click();
  await confirm();
  await cards.waitFor({ state: "detached" });

  await tab(/^(运行记录|Activity)$/);
  const resume = page.locator(".records blockquote");
  await resume.waitFor();
  assert.equal(await resume.textContent(), "Only in A");
  await choose("项目-B");
  await resume.waitFor({ state: "detached" });
  await choose("项目-A");
  await resume.waitFor();

  const procedures = page.locator(".procedures");
  await procedures.locator("summary").click();
  const rows = procedures.locator("details[open] > div");
  assert.equal(await rows.count(), 2);
  assert.match(await rows.first().textContent(), /100%/);
  assert.match(await rows.first().textContent(), /未上报.*未上报|Unreported.*Unreported/);
  await procedures.locator("summary").click();
  await button(/启用复用|Enable reuse/, procedures).click();
  await confirm();
  await procedures.locator("[data-stage=enabled]").waitFor();
  await button(/填入草稿|Use in draft/, procedures).click();
  assert.equal(await page.locator(".records textarea").inputValue(), "Check dependencies");
  const create = button(/生成草稿|Create draft/);
  await create.click();
  await page.getByText(/复用步骤|Reused steps/).waitFor();
  await button(/填入草稿|Use in draft/, procedures).click();
  await page.locator(".records .square-switch-row").click();
  await create.click();
  await page
    .locator(".records article")
    .getByText(/重新规划|Replanned/)
    .waitFor();
  assert.ok(!(await page.locator(".records form").getByRole("switch").isChecked()));
  if (theme === "dark") {
    await button(/标记错误|Mark incorrect/, procedures).click();
    await confirm();
    await procedures.getByText(/已标记错误|Marked incorrect/).waitFor();
  } else {
    await button(/暂停|Pause/, procedures).click();
  }
  await procedures.locator("[data-stage=paused]").waitFor();
  await button(/遗忘流程|Forget process/, procedures).click();
  await confirm();
  await procedures.locator("article").waitFor({ state: "detached" });
  assert.deepEqual(errors, []);
  await page.close();
  console.log("memory and procedures", theme, width, locale, "passed");
}

try {
  await server.listen();
  browser = await chromium.launch({
    executablePath: process.env.MISTYBERRY_TEST_CHROME ?? "/opt/google/chrome/chrome",
  });
  await checkMemory("light", 640, "en-US");
  await checkMemory("dark", 1248, "zh-CN");
  await checkChat("dark", 1248, "no-preference");
  await checkChat("light", 640, "reduce");
} finally {
  await browser?.close();
  await server.close();
}
