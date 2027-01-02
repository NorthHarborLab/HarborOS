import { expect, test } from "@playwright/test";
import { fileURLToPath } from "node:url";
import { createServer } from "vite";
import vue from "@vitejs/plugin-vue";

test("temporary password keeps focus and offers manual copy without clipboard access", async ({
  page,
}) => {
  const root = fileURLToPath(new URL("../../apps/system/user-management/web/", import.meta.url));
  // 在独立应用目录内解析其锁定的桌面 SDK, 不连接真实账号或授予系统剪贴板权限
  const server = await createServer({
    root,
    configFile: false,
    server: { host: "127.0.0.1", port: 0, hmr: false },
    plugins: [
      vue(),
      {
        name: "temporary-password-fixture",
        resolveId(id) {
          if (id === "/password-fixture.js") return root + "password-fixture.js";
        },
        load(id) {
          if (id !== root + "password-fixture.js") return;
          return `
          import { createApp, h, ref } from "vue";
          import { setDesktopLocale } from "@mistyberry/desktop-sdk";
          import "@mistyberry/desktop-sdk/ui/theme.css";
          import "./src/style.css";
          import Password from "./src/components/TemporaryPasswordModal.vue";
          const open = ref(false);
          window.addEventListener("languagechange", () => setDesktopLocale("en-US"));
          createApp({render() {
            return [h("button", {onClick: () => {open.value=true}}, "Open"),
              h(Password, {open:open.value,password:"example-only",onClose:()=>{open.value=false}})];
          }}).mount("#app");
        `;
        },
      },
    ],
  });
  try {
    await server.listen();
    const origin = server.resolvedUrls!.local[0]!;
    await page.route(origin, (route) =>
      route.fulfill({
        contentType: "text/html",
        body: '<div id="app"></div><script type="module" src="/password-fixture.js"></script>',
      }),
    );
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "clipboard", { value: undefined });
      document.execCommand = () => false;
    });
    await page.setViewportSize({ width: 640, height: 480 });
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.goto(origin);
    const trigger = page.getByRole("button", { name: "Open" });
    await trigger.focus();
    await page.keyboard.press("Enter");
    const dialog = page.getByRole("dialog");
    await expect(dialog).toContainText("一次性临时密码");
    await page.evaluate(() => window.dispatchEvent(new Event("languagechange")));
    await expect(dialog).toContainText("One-time temporary password");
    const copy = dialog.getByRole("button", { name: "Copy", exact: true });
    await page.keyboard.press("Shift+Tab");
    await expect(copy).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(dialog).toContainText("Copy manually");
    await expect(dialog.locator("code")).toBeFocused();
    expect(await page.evaluate(() => window.getSelection()?.toString())).toBe("example-only");
    await page.keyboard.press("Escape");
    await expect(dialog).not.toBeVisible();
    await expect(trigger).toBeFocused();
  } finally {
    await server.close();
  }
});
