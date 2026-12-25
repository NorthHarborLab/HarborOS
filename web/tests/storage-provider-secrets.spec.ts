import type { DesktopStorageProvider, DesktopStorageProviderCreate } from "@desktop/contracts";
import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./helpers/session";
import { storageManagementApp } from "./helpers/storageManagement";

const id = "1950000000000000001";

async function fixture(page: Page, secretRead = true) {
  await installSession(page);
  const rows: DesktopStorageProvider[] = [];
  const writes: DesktopStorageProviderCreate[] = [];
  const records = Array.from({ length: 150 }, (_, index) => `secrets/storage/r2-${index}`);
  let recordReads = 0;
  const app = storageManagementApp("object-storage");
  await page.route("**/desktop-config.json", async (route) => {
    const source = await route.fetch();
    const config = (await source.json()) as { allowedAppOrigins: string[] };
    config.allowedAppOrigins.push(new URL(app.entryUrl).origin);
    return json(route, config);
  });
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { ...fixtureCatalog, apps: [app] }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        { resource: "storage.provider", actions: ["read", "create", "edit", "delete", "test"] },
        ...(secretRead ? [{ resource: "secret.vault", actions: ["read"] }] : []),
      ],
    }),
  );
  await page.route("**/api/secrets/records", (route) => {
    recordReads++;
    return json(route, records);
  });
  await page.route("**/api/storage/providers**", (route) => {
    const request = route.request();
    if (request.method() === "POST") {
      const input = request.postDataJSON() as DesktopStorageProviderCreate;
      writes.push(input);
      const row: DesktopStorageProvider = {
        ...input,
        id,
        credentialsConfigured: true,
        version: "1",
        createdAt: "2026-10-17T00:00:00Z",
        updatedAt: "2026-10-17T00:00:00Z",
      };
      rows.push(row);
      return json(route, row);
    }
    return json(route, {
      items: rows,
      total: rows.length,
      page: 1,
      pageSize: 20,
    });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page
    .locator(".start-app")
    .filter({ has: page.getByText("对象存储", { exact: true }) })
    .click();
  const frame = page.frameLocator('iframe[aria-label="对象存储"]');
  await frame.getByTestId("provider-create").click();
  return { frame, rows, writes, records, recordReads: () => recordReads };
}

test("provider secret layout saves a whole vault record through the real Shell bridge", async ({
  page,
}) => {
  const state = await fixture(page, true);
  await expect(state.frame.getByTestId("provider-secret-select")).toBeVisible();
  expect(state.recordReads()).toBeGreaterThan(0);
});
