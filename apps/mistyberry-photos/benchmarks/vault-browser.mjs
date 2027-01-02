// Isolated test only. Stdout carries framed SDK calls; never print credentials or responses.
import { createRequire } from "node:module";
import { createInterface } from "node:readline";
import { readFile } from "node:fs/promises";
import { join } from "node:path";
import { randomUUID, createHash } from "node:crypto";
import { strict as assert } from "node:assert";
const { chromium, expect } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const root = join(process.env.MISTYBERRY_PHOTO_TEST_STAGE, "mistyberry-photos/web");
const browser = await chromium.launch({
  executablePath: process.env.CHROME_EXECUTABLE_PATH || "/opt/google/chrome/chrome",
});
const replies = createInterface({ input: process.stdin })[Symbol.asyncIterator]();
let chain = Promise.resolve();
let step = 1;
try {
  const page = await browser.newPage({ viewport: { width: 1080, height: 710 } });
  page.setDefaultTimeout(10000);
  await page.exposeFunction("bridge", (p) => {
    const pending = chain.then(async () => {
      process.stdout.write(JSON.stringify({ path: p.path, body: p.body, method: p.method }) + "\n");
      const res = await replies.next();
      if (res.done) throw Error();
      return JSON.parse(res.value);
    });
    chain = pending.catch(() => {});
    return pending;
  });
  await page.route("**/*", async (route) => {
    const url = new URL(route.request().url());
    if (url.origin === "https://shell.test" && url.pathname === "/")
      return route.fulfill({
        contentType: "text/html",
        body: "<style>body{margin:0}iframe{width:100%;height:100%;border:0}</style><body></body>",
      });
    if (
      url.origin !== "https://photos.test" ||
      !/^\/(index\.html|assets\/[a-zA-Z0-9._-]+)$/.test(url.pathname)
    )
      return route.abort();
    return route.fulfill({ path: join(root, url.pathname) });
  });
  await page.goto("https://shell.test/");
  await page.evaluate(() => {
    const context = {
      hostOrigin: location.origin,
      instanceId: "app",
      sessionId: "session",
      generation: 1,
      locale: "zh-CN",
      theme: "dark",
      timeZone: "UTC",
    };
    const frame = document.createElement("iframe");
    addEventListener("message", async ({ source, origin, data: m }) => {
      if (
        source !== frame.contentWindow ||
        origin !== "https://photos.test" ||
        m.kind !== "request"
      )
        return;
      let result = [];
      if (m.method === "ready") result = context;
      if (m.method === "appBackend.request") result = await window.bridge(m.params);
      if (m.method === "appBackend.createStreamTicket") result = {};
      source.postMessage({ ...m, kind: "response", ok: true, result }, origin);
    });
    frame.src =
      "https://photos.test/index.html#desktop=" + encodeURIComponent(btoa(JSON.stringify(context)));
    document.body.appendChild(frame);
  });
  const f = page.frameLocator("iframe");
  await f.getByRole("button", { name: "隐私保护中心" }).click();
  const d = f.getByRole("dialog", { name: "隐私保护中心" });
  step = 2;
  await d.getByRole("checkbox").check();
  await d.getByRole("button", { name: "加密保存 · 1" }).click();
  const pass = randomUUID();
  step = 3;
  await d.getByPlaceholder("私密相册口令").fill(pass);
  await d.getByPlaceholder("确认新口令").fill(pass);
  await d.getByText("创建私密相册").click();
  await d.getByText("已妥善保存").click();
  step = 4;
  await d.getByRole("checkbox", { name: /确认撤销/ }).check();
  await d.getByRole("button", { name: "加密保存", exact: true }).click();
  const entry = d.getByRole("button", { name: "加密备份", exact: true });
  await expect(entry).toHaveCount(1, { timeout: 12000 });
  step = 5;
  const save = async (button) => {
    const event = page.waitForEvent("download");
    await button.click();
    return readFile(await (await event).path());
  };
  const archive = await save(entry);
  await d.getByText("立即锁定").click();
  await expect(entry).toHaveCount(0);
  step = 6;
  await d.getByPlaceholder("私密相册口令").fill(pass);
  await d.getByRole("button", { name: "解锁", exact: true }).click();
  await d.getByText("从加密备份恢复", { exact: true }).click();
  await d
    .locator("input[type=file]")
    .setInputFiles({ name: "copy.hvault", mimeType: "application/octet-stream", buffer: archive });
  await d.getByPlaceholder("备份时的口令或恢复码").fill(pass);
  await d.getByText("验证并恢复副本", { exact: true }).click();
  await expect(entry).toHaveCount(2, { timeout: 12000 });
  step = 7;
  const downloads = d.getByRole("button", { name: "导出明文副本", exact: true });
  await expect(downloads).toHaveCount(2);
  for (const button of await downloads.all()) {
    const bytes = await save(button);
    assert.equal(createHash("sha256").update(bytes).digest("hex"), process.argv[2]);
  }
  await page.close();
} catch {
  process.exitCode = step;
} finally {
  await browser.close();
  process.stdin.destroy();
}
