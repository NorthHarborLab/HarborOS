import { isolationHeaders } from "../vite.shared";
import { expect, test } from "@playwright/test";
import config from "../playwright.config";
import { fixtureCatalog, installSession, json } from "./helpers/session";

test.use({
  launchOptions: {
    ...config.use?.launchOptions,
    args: ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"],
  },
});

for (const grant of [true, false]) {
  test(`workbench cross-origin microphone with media permission ${grant}`, async ({ page }) => {
    await installSession(page);
    const app = {
      ...fixtureCatalog.apps[0]!,
      id: "dev-workbench",
      name: "研发工作台",
      entryUrl: "http://127.0.0.1:5681/workbench-media",
      devWorkbench: true,
      permissions: ["dev.project/read"],
      optionalPermissions: ["dev.session/read", "dev.session/execute", "dev.session/media"],
    };
    await page.route("**/api/identity/auth/desktop-catalog", (route) =>
      json(route, { apps: [app] }),
    );
    await page.route("**/api/identity/admin/access**", (route) =>
      json(route, {
        isHighestAdministrator: false,
        permissions: [
          { resource: "dev.project", actions: ["read"] },
          {
            resource: "dev.session",
            actions: grant ? ["read", "execute", "media"] : ["read", "execute"],
          },
        ],
      }),
    );
    await page.route("**/workbench-media**", (route) =>
      route.fulfill({
        contentType: "text/html",
        headers: isolationHeaders,
        body: "<p>capture fixture</p>",
      }),
    );
    await page.goto("/");
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(".start-app").filter({ hasText: app.name }).click();
    const frame = page.frameLocator('iframe[aria-label="研发工作台"]');
    const status = () =>
      frame.getByText("capture fixture", { exact: true }).evaluate(async () => {
        const { featurePolicy } = document as Document & {
          featurePolicy: { allowsFeature(name: string): boolean; features(): string[] };
        };
        const speech = "on-device-speech-recognition";
        const local = featurePolicy.features().includes(speech)
          ? featurePolicy.allowsFeature(speech)
          : null;
        let recording = false;
        try {
          const stream = await navigator.mediaDevices.getUserMedia({ audio: true, video: false });
          recording = stream.getAudioTracks().some((track) => track.readyState === "live");
          stream.getTracks().forEach((track) => track.stop());
        } catch (error) {
          if (!(error instanceof DOMException) || error.name !== "NotAllowedError") throw error;
        }
        return { recording, local };
      });
    const current = await status();
    expect(current.recording).toBe(grant);
    if (current.local !== null) expect(current.local).toBe(grant);
    if (grant) {
      const child = page.frames().find((item) => item.url().includes("/workbench-media"))!;
      await child.goto("http://127.0.0.1:5682/workbench-media");
      const foreign = await status();
      expect(foreign.recording).toBe(false);
      if (foreign.local !== null) expect(foreign.local).toBe(false);
    }
  });
}
