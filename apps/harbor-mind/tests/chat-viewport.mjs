import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const { chromium } = createRequire(new URL("../../../web/package.json", import.meta.url))("@playwright/test");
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
  const gap = () => chat.evaluate(el => el.scrollHeight - el.clientHeight - el.scrollTop);
  const settle = () => page.evaluate(() => new Promise(resolve =>
    requestAnimationFrame(() => requestAnimationFrame(() => resolve(true)))));
  // Don't let another delta change scrollHeight between layout and measurement.
  async function checkLine(line) {
    await page.waitForFunction(n => window.resumeReply?.line === n, line);
    await settle();
    assert.equal(await chat.locator(".writing").count(), 1);
    assert.ok(Math.abs(await gap()) <= 2, `not at bottom on line ${line}`);
  }
  const resume = () => page.evaluate(() => {
    const { resolve } = window.resumeReply;
    delete window.resumeReply;
    resolve();
  });
  await input.fill("请逐行回复");
  await input.press("Enter");
  await checkLine(16);
  assert.ok(await chat.evaluate(el => el.scrollTop > 0), "test needs overflowing content");
  await chat.evaluate(el => { el.scrollTop = 0; });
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
  await chat.evaluate(el => { el.scrollTop = 0; });
  await settle();
  assert.ok(await gap() > 160, "cannot browse history");
  assert.deepEqual(await wave.boundingBox(), fixed, "wave moved with messages");
  await input.fill("继续");
  await input.press("Enter");
  await checkLine(16);
  assert.deepEqual(errors, []);
  await page.close();
  console.log(theme, width, reducedMotion, "passed");
}

try {
  await server.listen();
  browser = await chromium.launch({ executablePath: process.env.HARBOR_TEST_CHROME ?? "/opt/google/chrome/chrome" });
  await checkChat("dark", 1248, "no-preference");
  await checkChat("light", 640, "reduce");
} finally {
  await browser?.close();
  await server.close();
}
