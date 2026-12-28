// Invoked only by the isolated Kernel integration test. Tokens never appear in command lines or logs.
import { createRequire } from "node:module";
import { readFileSync } from "node:fs";
import { strict as assert } from "node:assert";
const { chromium, expect } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const { mode, url, code, port, pin, photo } = JSON.parse(readFileSync(0, "utf8"));
const endpoint = "https://transfers.test/public-transfer";
assert(url.startsWith(endpoint + "#") && Number.isInteger(port) && port > 0 && port <= 65535);
assert(/^[A-Za-z0-9+/]{43}=$/.test(pin));
const browser = await chromium.launch({
  executablePath: process.env.CHROME_EXECUTABLE_PATH || "/opt/google/chrome/chrome",
  args: [
    "--no-proxy-server",
    "--host-resolver-rules=MAP transfers.test 127.0.0.1:" + port,
    "--ignore-certificate-errors-spki-list=" + pin,
  ],
});
// Keep failures identifiable by the parent test without forwarding credentials or request URLs.
const stages = {
  launch: 10,
  connect: 11,
  status: 12,
  certificate: 13,
  headers: 14,
  fragment: 15,
  form: 16,
  upload: 17,
  invalidCode: 20,
  denied: 21,
  submit: 22,
  decode: 23,
  preview: 24,
  isolation: 26,
};
let step = stages.launch;
try {
  const context = await browser.newContext();
  const page = await context.newPage();
  page.setDefaultTimeout(10000);
  const errors = [];
  const statuses = [];
  page.on("pageerror", () => errors.push("page"));
  page.on("request", (r) => {
    if (r.url().startsWith("blob:https://transfers.test/")) return;
    if (r.url().split("#")[0] !== endpoint || r.headers().authorization || r.headers().cookie)
      errors.push("request");
  });
  page.on("response", (response) => {
    if (response.request().method() === "POST") statuses.push(response.status());
  });
  step = stages.connect;
  const html = await page.goto(url);
  step = stages.status;
  assert.equal(html?.status(), 200);
  step = stages.certificate;
  assert((await html.securityDetails())?.protocol.startsWith("TLS"));
  step = stages.headers;
  assert.equal(html.headers()["cache-control"], "no-store");
  assert.equal(html.headers()["referrer-policy"], "no-referrer");
  assert.match(html.headers()["content-security-policy"], /frame-ancestors 'none'/);
  step = stages.fragment;
  assert(await page.evaluate(() => window.isSecureContext && !location.hash));
  step = stages.form;
  const status = page.getByRole("status");
  if (mode === "collect") {
    await page.getByLabel("照片").setInputFiles({
      name: "fixture.jpg",
      mimeType: "image/jpeg",
      buffer: Buffer.from(photo, "base64"),
    });
    await page.getByRole("button", { name: "提交" }).click();
    step = stages.upload;
    await expect(status).toHaveText("已提交。");
    assert.deepEqual(statuses, [204]);
  } else {
    const input = page.getByLabel("访问码");
    const open = page.getByRole("button", { name: "打开" });
    if (mode === "preview") {
      step = stages.invalidCode;
      await input.fill((code[0] === "0" ? "1" : "0") + code.slice(1));
      await open.click();
      step = stages.denied;
      await expect(status).toContainText("访问失败");
      await expect(open).toBeEnabled();
    }
    step = stages.submit;
    await input.fill(code);
    await open.click();
    if (mode === "preview") {
      step = stages.decode;
      await expect
        .poll(() => page.locator("img").evaluate((img) => img.naturalWidth))
        .toBeGreaterThan(0);
      step = stages.preview;
      assert.deepEqual(statuses, [404, 200]);
    } else {
      assert.equal(mode, "revoked");
      step = stages.denied;
      await expect(status).toContainText("访问失败");
      await expect(page.locator("img")).toBeHidden();
      assert.deepEqual(statuses, [404]);
    }
  }
  step = stages.isolation;
  assert.deepEqual(errors, []);
  await context.close();
} catch {
  console.error("TLS transfer test failed at", mode);
  process.exitCode = step;
} finally {
  await browser.close();
}
