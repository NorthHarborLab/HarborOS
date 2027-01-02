import { shellColors } from "./helpers/theme";
import { expect, test, type Page, type Route } from "@playwright/test";
import type { AppManifest } from "@desktop/core";
import { fixtureCatalog, installSession, json } from "./helpers/session";

const moduleUrl = process.env.MISTYBERRY_SECRET_MANAGEMENT_URL ?? "http://127.0.0.1:5726/";
process.env.MISTYBERRY_SECRET_MANAGEMENT_URL ??= moduleUrl;
const app: AppManifest = {
  id: "secret-management",
  packageName: "@mistyberry/secret-management",
  menuId: "secret.vault",
  name: "身份与授权中心",
  description: "密钥管理、TPM 保护、TLS 证书与 SSH CA 授权",
  icon: "KeyRound",
  version: "1.2.0",
  entryUrl: moduleUrl,
  protocolVersion: 1,
  permissions: ["secret.vault/read"],
  optionalPermissions: [
    "secret.vault/reveal",
    "secret.vault/create",
    "secret.vault/edit",
    "secret.vault/export",
    "secret.vault/delete",
  ],
  secretManagement: true,
  defaultSize: { width: 1120, height: 720 },
  minSize: { width: 820, height: 520 },
};

async function fixture(page: Page) {
  await installSession(page);
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { apps: [...fixtureCatalog.apps, app] }),
  );
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        {
          resource: "secret.vault",
          actions: ["read", "reveal", "create", "edit", "delete", "export"],
        },
      ],
    }),
  );
  const state = {
    data: {
      password: "initial-secret",
      retries: 2,
      enabled: true,
      empty: null,
      markup: '<img src=x onerror="alert(1)">\nnext',
    } as Record<string, unknown>,
    version: 1,
    revealAttempts: 0,
    writes: 0,
    creates: [] as Array<Record<string, unknown>>,
    conflict: false,
    mfaUnavailable: false,
  };
  await page.route("**/api/secrets**", async (route: Route) => {
    const request = route.request(),
      url = new URL(request.url()),
      suffix = url.pathname.slice("/api/secrets".length);
    if (request.method() === "GET" && suffix === "/access")
      return json(route, {
        mfaRequired: false,
        tpmReady: true,
        activeProtectionMode: "tpm2",
        hasUsbKey: false,
        hasMasterPassword: false,
        canUseUsbKey: false,
        canSetPassword: false,
      });
    if (request.method() === "GET")
      return json(route, {
        items: [
          {
            path: "notification",
            name: "notification",
            isDirectory: false,
            version: state.version,
            updatedAt: "2026-10-17T00:00:00Z",
            deleted: false,
          },
        ],
        total: 1,
        offset: Number(url.searchParams.get("offset")),
        limit: Number(url.searchParams.get("limit")),
      });
    const body = request.postDataJSON() as Record<string, unknown>;
    if (suffix === "/reveal") {
      state.revealAttempts++;
      if (state.mfaUnavailable)
        return json(route, { code: "mfa_unavailable", message: "没有可用 MFA" }, 409);
      if (!body.mfaCode) return json(route, { code: "mfa_required", message: "需要 MFA" }, 428);
      if (body.mfaCode !== "123456")
        return json(route, { code: "invalid-credentials", message: "动态码无效" }, 401);
      return json(route, { path: "notification", version: state.version, data: state.data });
    }
    if (request.method() === "POST" && suffix === "") {
      state.creates.push(body);
      return json(route, {
        path: body.path,
        version: 1,
        updatedAt: "2026-10-17T00:00:30Z",
        deleted: false,
      });
    }
    if (request.method() === "PUT") {
      state.writes++;
      if (state.conflict)
        return json(route, { code: "secret_version_conflict", message: "版本冲突" }, 409);
      if (body.mfaCode !== "123456")
        return json(route, { code: "mfa_required", message: "需要 MFA" }, 428);
      state.data = body.data as Record<string, unknown>;
      state.version++;
      return json(route, {
        path: "notification",
        version: state.version,
        updatedAt: "2026-10-17T00:01:00Z",
        deleted: false,
      });
    }
    return json(route, { code: "invalid_request", message: "unexpected" }, 400);
  });
  return state;
}

async function editableLifecycleFixture(page: Page) {
  await installSession(page);
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { apps: [...fixtureCatalog.apps, app] }),
  );
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        {
          resource: "secret.vault",
          actions: ["read", "reveal", "create", "edit", "delete", "export"],
        },
      ],
    }),
  );
  const state = {
    path: "workflow",
    data: { password: "before", obsolete: "remove-me" } as Record<string, unknown>,
    version: 1,
    deleted: false,
    requests: [] as Array<{ method: string; body: Record<string, unknown> }>,
  };
  await page.route("**/api/secrets**", async (route: Route) => {
    const request = route.request();
    const url = new URL(request.url());
    const suffix = url.pathname.slice("/api/secrets".length);
    if (request.method() === "GET" && suffix === "/access")
      return json(route, {
        mfaRequired: false,
        tpmReady: true,
        activeProtectionMode: "tpm2",
        hasUsbKey: false,
        hasMasterPassword: false,
        canUseUsbKey: false,
        canSetPassword: false,
      });
    if (request.method() === "GET")
      return json(route, {
        items: [
          {
            path: state.path,
            name: state.path,
            isDirectory: false,
            version: state.version,
            updatedAt: "2026-10-17T00:00:00Z",
            deleted: state.deleted,
          },
        ],
        total: 1,
        offset: Number(url.searchParams.get("offset")),
        limit: Number(url.searchParams.get("limit")),
      });
    const body = request.postDataJSON() as Record<string, unknown>;
    state.requests.push({ method: request.method(), body });
    if (suffix === "/reveal") {
      if (state.deleted) return json(route, { code: "secret_not_found", message: "已删除" }, 404);
      return json(route, { path: state.path, version: state.version, data: state.data });
    }
    if (request.method() === "PUT") {
      if (body.version !== state.version)
        return json(route, { code: "secret_version_conflict", message: "版本冲突" }, 409);
      state.data = body.data as Record<string, unknown>;
      state.version++;
      return json(route, {
        path: state.path,
        version: state.version,
        updatedAt: "2026-10-17T00:01:00Z",
        deleted: false,
      });
    }
    if (request.method() === "POST" && suffix === "/delete") {
      state.deleted = true;
      return json(route, {
        path: state.path,
        version: body.version,
        deleted: true,
        currentVersion: state.version,
        currentVersionDeleted: true,
      });
    }
    if (request.method() === "POST" && suffix === "") {
      if (!state.deleted)
        return json(route, { code: "secret_version_conflict", message: "密钥仍有效" }, 409);
      state.path = String(body.path);
      state.data = body.data as Record<string, unknown>;
      state.version++;
      state.deleted = false;
      return json(route, {
        path: state.path,
        version: state.version,
        updatedAt: "2026-10-17T00:02:00Z",
        deleted: false,
      });
    }
    return json(route, { code: "invalid_request", message: "unexpected" }, 400);
  });
  return state;
}

async function openSecretManagement(page: Page) {
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "身份与授权中心" }).click();
  return page.frameLocator('iframe[aria-label="身份与授权中心"]');
}

test("secret management theme layout follows the initial desktop theme and live changes", async ({
  page,
}) => {
  const state = await editableLifecycleFixture(page);
  state.data = { token: "example", retries: 2, enabled: true, empty: null };
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(
      route,
      route.request().method() === "PUT"
        ? route.request().postDataJSON()
        : {
            themeMode: "dark",
            accentColor: "#2674df",
            wallpaperId: "aurora",
            backgroundColor: "#12243b",
            shortcutAppIds: ["desktop-example"],
            version: 1,
          },
    ),
  );
  const frame = await openSecretManagement(page);
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  let theme = await shellColors(page);
  await expect(frame.locator(".secret-page")).toHaveCSS("background-color", theme.canvas);
  await expect(frame.locator(".secret-main-stage")).toHaveCSS("background-color", theme.surface);
  await expect(frame.locator(".secret-page")).toHaveCSS("color", theme.text);
  await expect(frame.locator(".secret-nav-rail")).toHaveCSS("background-color", theme.muted);
  await expect(frame.locator(".vxe-table--header-wrapper").first()).toHaveCSS(
    "background-color",
    theme.muted,
  );
  await frame.getByRole("button", { name: "workflow", exact: true }).click();
  const viewer = frame.getByTestId("secret-json-viewer");
  await expect(viewer).toHaveCSS("background-color", theme.muted);
  await expect(viewer.locator(".json-key").first()).toHaveCSS("color", "rgb(196, 167, 255)");
  await expect(viewer.locator(".json-string").first()).toHaveCSS("color", theme.success);
  await expect(viewer.locator(".json-number")).toHaveCSS("color", theme.warning);
  await expect(viewer.locator(".json-literal").first()).toHaveCSS("color", "rgb(139, 184, 255)");
  await page.screenshot({ path: "test-results/secret-management-dark.png" });
  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  const editor = frame.getByRole("dialog", { name: "新建密钥", exact: true });
  await expect(editor).toHaveCSS("background-color", theme.elevated);
  await expect(editor.getByLabel("完整密钥路径（相对项目根）", { exact: true })).toHaveCSS(
    "background-color",
    theme.control,
  );
  await page.screenshot({ path: "test-results/secret-management-dark-editor.png" });
  await editor.getByRole("button", { name: "取消", exact: true }).click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "个性化", exact: true }).click();
  const preferences = page.getByRole("dialog", { name: "桌面个性化" });
  await preferences.getByRole("radio", { name: "浅色", exact: true }).check();
  await preferences.getByLabel("自定义主题色").fill("#ffeeaa");
  await preferences.getByRole("button", { name: "保存", exact: true }).click();
  await expect(preferences).toBeHidden();
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "light");
  theme = await shellColors(page);
  await expect(frame.locator(".secret-page")).toHaveCSS("background-color", theme.canvas);
  await expect(frame.locator(".secret-main-stage")).toHaveCSS("background-color", theme.surface);
  await expect(frame.getByRole("button", { name: "新建密钥", exact: true })).toHaveCSS(
    "background-color",
    theme.accent,
  );
  await expect(frame.getByRole("button", { name: "新建密钥", exact: true })).toHaveCSS(
    "color",
    theme.onAccent,
  );
  await expect(viewer).toBeHidden();
  await frame.getByRole("button", { name: "workflow", exact: true }).click();
  await expect(viewer.locator(".json-key").first()).toHaveCSS("color", "rgb(124, 58, 237)");
  await page.screenshot({ path: "test-results/secret-management-light.png" });
});

test("edits fields, reads saved values, recreates a deleted path and edits the new version", async ({
  page,
}) => {
  const state = await editableLifecycleFixture(page);
  const frame = await openSecretManagement(page);
  await expect(frame.getByRole("button", { name: "workflow", exact: true })).toBeVisible();

  await expect(frame.locator(".table-row-actions:visible").first()).toBeVisible();
  await frame
    .locator(".table-row-actions:visible")
    .first()
    .getByRole("button", { name: "编辑", exact: true })
    .click();
  let editor = frame.getByRole("dialog", { name: "编辑密钥", exact: true });
  let fields = editor.getByTestId("secret-fields");
  let rows = fields.locator(":scope > .field-row");
  await rows.nth(0).locator("[data-secret-value]").fill("after");
  await rows.nth(1).locator("[data-secret-remove]").click();
  await fields.locator(":scope > [data-secret-add-field]").click();
  rows = fields.locator(":scope > .field-row");
  await rows.nth(1).locator("[data-secret-key]").fill("enabled");
  await rows.nth(1).locator("[data-secret-type]").selectOption("boolean");
  await rows.nth(1).locator("[data-secret-value]").selectOption("true");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).toBeHidden();
  expect(state.data).toEqual({ password: "after", enabled: true });

  await frame.getByRole("button", { name: "workflow", exact: true }).click();
  await expect(frame.getByTestId("secret-json-viewer")).toContainText('"password": "after"');
  await expect(frame.getByTestId("secret-json-viewer")).toContainText('"enabled": true');
  await frame.getByRole("button", { name: "关闭详情", exact: true }).click();

  await expect(frame.locator(".table-row-actions:visible").first()).toBeVisible();
  await frame
    .locator(".table-row-actions:visible")
    .first()
    .getByRole("button", { name: "删除版本", exact: true })
    .click();
  await frame
    .getByRole("dialog", { name: "删除密钥版本", exact: true })
    .getByRole("button", { name: "删除版本", exact: true })
    .click();
  await expect.poll(() => state.deleted).toBe(true);
  await frame
    .getByRole("status")
    .filter({ hasText: "指定版本已软删除" })
    .getByRole("button", { name: "关闭提示", exact: true })
    .click();

  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  const create = frame.getByRole("dialog", { name: "新建密钥", exact: true });
  await create.getByLabel("完整密钥路径（相对项目根）", { exact: true }).fill("workflow");
  fields = create.getByTestId("secret-fields");
  await fields.locator(":scope > [data-secret-add-field]").click();
  rows = fields.locator(":scope > .field-row");
  await rows.nth(0).locator("[data-secret-key]").fill("token");
  await rows.nth(0).locator("[data-secret-value]").fill("recreated");
  await create.getByRole("button", { name: "创建", exact: true }).click();
  await expect(create).toBeHidden();
  expect(state.data).toEqual({ token: "recreated" });

  await expect(frame.locator(".table-row-actions:visible").first()).toBeVisible();
  await frame
    .locator(".table-row-actions:visible")
    .first()
    .getByRole("button", { name: "编辑", exact: true })
    .click();
  editor = frame.getByRole("dialog", { name: "编辑密钥", exact: true });
  await editor.getByTestId("secret-fields").locator("[data-secret-value]").fill("recreated-again");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).toBeHidden();
  expect(state.data).toEqual({ token: "recreated-again" });
  expect(state.requests.map((request) => request.method)).toEqual([
    "POST",
    "PUT",
    "POST",
    "POST",
    "POST",
    "POST",
    "PUT",
  ]);
});

test("secret management layout requires current MFA, preserves conflict drafts, paginates internally and never persists plaintext", async ({
  page,
}) => {
  test.setTimeout(60_000);
  const state = await fixture(page);
  await page.setViewportSize({ width: 1200, height: 760 });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "身份与授权中心" }).click();
  const frame = page.frameLocator('iframe[aria-label="身份与授权中心"]');
  await expect(frame.getByRole("button", { name: "notification", exact: true })).toBeVisible({
    timeout: 15_000,
  });
  await expect(frame.getByRole("button", { name: "刷新", exact: true })).toHaveCount(1);
  await expect(frame.getByRole("button", { name: "导出", exact: true })).toHaveCount(0);
  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  let createDialog = frame.getByRole("dialog", { name: "新建密钥", exact: true });
  const pathInput = createDialog.getByLabel("完整密钥路径（相对项目根）", { exact: true });
  await expect(pathInput).toHaveAttribute("placeholder", /根目录示例 smtp/);
  const dialogLayout = await createDialog.evaluate((dialog) => {
    const header = dialog.querySelector<HTMLElement>(".modal-title")!;
    const body = dialog.querySelector<HTMLElement>(".modal-body")!;
    const footer = dialog.querySelector<HTMLElement>(".modal-footer")!;
    const bounds = dialog.getBoundingClientRect();
    return {
      width: bounds.width,
      height: bounds.height,
      headerTop: header.getBoundingClientRect().top,
      bodyTop: body.getBoundingClientRect().top,
      bodyBottom: body.getBoundingClientRect().bottom,
      footerTop: footer.getBoundingClientRect().top,
      footerBottom: footer.getBoundingClientRect().bottom,
      overflowY: getComputedStyle(body).overflowY,
    };
  });
  expect(dialogLayout.width).toBeGreaterThan(600);
  expect(dialogLayout.headerTop).toBeGreaterThanOrEqual(0);
  expect(dialogLayout.bodyTop).toBeGreaterThan(dialogLayout.headerTop);
  expect(dialogLayout.footerTop).toBeGreaterThanOrEqual(dialogLayout.bodyBottom - 1);
  expect(dialogLayout.footerBottom).toBeLessThanOrEqual(760);
  expect(dialogLayout.overflowY).toBe("auto");
  await pathInput.fill("smtp");
  await createDialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(pathInput).toHaveValue("");
  await createDialog.screenshot({
    path: "test-results/secret-management/create-1200.png",
  });
  await createDialog.getByRole("button", { name: "取消", exact: true }).click();

  const frameElement = page.locator('iframe[aria-label="身份与授权中心"]');
  await frameElement.evaluate((element) => {
    element.style.setProperty("width", "720px", "important");
    element.style.setProperty("height", "480px", "important");
  });
  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  createDialog = frame.getByRole("dialog", { name: "新建密钥", exact: true });
  for (let index = 0; index < 8; index++)
    await createDialog.locator("[data-secret-add-field]").first().click();
  await createDialog.getByRole("button", { name: "最大化", exact: true }).click();
  const maximizedLayout = await createDialog.evaluate((dialog) => {
    const body = dialog.querySelector<HTMLElement>(".modal-body")!;
    const footer = dialog.querySelector<HTMLElement>(".modal-footer")!;
    const bounds = dialog.getBoundingClientRect();
    return {
      width: bounds.width,
      height: bounds.height,
      bodyScrollHeight: body.scrollHeight,
      bodyHeight: body.clientHeight,
      footerBottom: footer.getBoundingClientRect().bottom,
    };
  });
  expect(maximizedLayout.width).toBeGreaterThan(650);
  expect(maximizedLayout.width).toBeLessThanOrEqual(720);
  expect(maximizedLayout.height).toBeLessThanOrEqual(480);
  expect(maximizedLayout.bodyScrollHeight).toBeGreaterThanOrEqual(maximizedLayout.bodyHeight);
  expect(maximizedLayout.footerBottom).toBeLessThanOrEqual(480);
  await createDialog.screenshot({
    path: "test-results/secret-management/create-narrow-short-maximized.png",
  });
  await createDialog.getByRole("button", { name: "还原窗口", exact: true }).click();
  await createDialog.getByRole("button", { name: "取消", exact: true }).click();
  await frameElement.evaluate((element) => {
    element.style.removeProperty("width");
    element.style.removeProperty("height");
  });
  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  createDialog = frame.getByRole("dialog", { name: "新建密钥", exact: true });
  await createDialog.getByLabel("完整密钥路径（相对项目根）", { exact: true }).fill("smtp");
  const rootFields = createDialog.getByTestId("secret-fields");
  await rootFields.locator(":scope > [data-secret-add-field]").click();
  const firstField = rootFields.locator(":scope > .field-row").first();
  await firstField.locator("[data-secret-key]").fill("message");
  await firstField.locator("[data-secret-value]").fill("line one\nline two");
  await rootFields.locator(":scope > [data-secret-add-field]").click();
  const nestedField = rootFields.locator(":scope > .field-row").nth(1);
  await nestedField.locator("[data-secret-key]").fill("nested.value");
  await nestedField.locator("[data-secret-type]").selectOption("object");
  await nestedField.locator("[data-secret-add-field]").click();
  const childField = nestedField.locator(".field-row").first();
  await childField.locator("[data-secret-key]").fill("enabled");
  await childField.locator("[data-secret-type]").selectOption("boolean");
  await childField.locator("[data-secret-value]").selectOption("true");
  await rootFields.locator(":scope > [data-secret-add-field]").click();
  const numberField = rootFields.locator(":scope > .field-row").nth(2);
  await numberField.locator("[data-secret-key]").fill("count");
  await numberField.locator("[data-secret-type]").selectOption("number");
  await numberField.locator("[data-secret-value]").fill("01");
  await createDialog.getByRole("button", { name: "创建", exact: true }).click();
  await expect(createDialog.getByRole("alert")).toContainText("有效的 JSON 数字");
  await numberField.locator("[data-secret-value]").fill("2");
  await rootFields.locator(":scope > [data-secret-add-field]").click();
  const arrayField = rootFields.locator(":scope > .field-row").nth(3);
  await arrayField.locator("[data-secret-key]").fill("items");
  await arrayField.locator("[data-secret-type]").selectOption("array");
  await arrayField.locator("[data-secret-add-item]").click();
  const arrayItem = arrayField.locator(".array-row").first();
  await arrayItem.locator("[data-secret-type]").selectOption("null");
  await rootFields.locator(":scope > [data-secret-add-field]").click();
  const duplicate = rootFields.locator(":scope > .field-row").nth(4);
  await duplicate.locator("[data-secret-key]").fill("count");
  await createDialog.getByRole("button", { name: "创建", exact: true }).click();
  await expect(createDialog.getByRole("alert")).toContainText("重复字段");
  await duplicate.locator("[data-secret-remove]").click();
  await createDialog.screenshot({
    path: "test-results/secret-management/key-value-form-populated.png",
  });
  await createDialog.getByRole("button", { name: "创建", exact: true }).click();
  await expect(createDialog).toBeHidden();
  expect(state.creates).toHaveLength(1);
  expect(state.creates[0]).toMatchObject({
    path: "smtp",
    data: { message: "line one\nline two", "nested.value": { enabled: true }, count: 2 },
  });
  await frame.getByRole("button", { name: "notification", exact: true }).first().click();
  const mfa = frame.getByRole("dialog", { name: "验证 MFA" });
  await expect(mfa).toBeVisible();
  const mfaBox = await mfa.boundingBox();
  expect(mfaBox?.width).toBeGreaterThan(600);
  expect(mfaBox?.height).toBeGreaterThan(180);
  await mfa.screenshot({
    path: "test-results/secret-management/mfa-1200.png",
  });
  await mfa.getByLabel("验证码").fill("111111");
  await mfa.getByRole("button", { name: "验证" }).click();
  await expect(frame.getByText(/动态验证码无效或已使用/)).toBeVisible();
  await mfa.getByLabel("验证码").fill("123456");
  await mfa.getByRole("button", { name: "验证" }).click();
  await expect(mfa).toBeHidden();
  await page.waitForTimeout(250);
  const viewer = frame.getByTestId("secret-json-viewer");
  await expect(viewer).toContainText("initial-secret");
  await expect(viewer.locator(".json-key")).toHaveCount(5);
  await expect(viewer).toContainText("<img src=x onerror=");
  await expect(viewer.locator("img,textarea,input")).toHaveCount(0);
  await viewer.screenshot({
    path: "test-results/secret-management/formatted-viewer.png",
  });
  await frame
    .getByRole("complementary", { name: "密钥详情" })
    .getByRole("button", { name: "编辑", exact: true })
    .click();
  const editor = frame.getByRole("dialog", { name: "编辑密钥" });
  const editRows = editor.getByTestId("secret-fields").locator(":scope > .field-row");
  await editRows.nth(0).locator("[data-secret-value]").fill("changed-secret");
  await editRows.nth(1).locator("[data-secret-value]").fill("3");
  await editRows.nth(2).locator("[data-secret-value]").selectOption("false");
  state.conflict = true;
  await editor.getByRole("button", { name: "保存" }).click();
  await mfa.getByLabel("验证码").fill("123456");
  await mfa.getByRole("button", { name: "验证" }).click();
  await expect(frame.getByText(/版本已变化/)).toBeVisible();
  await expect(editRows.nth(0).locator("[data-secret-value]")).toHaveValue("changed-secret");
  expect(state.writes).toBe(1);
  await editor.getByRole("button", { name: "取消", exact: true }).click();
  state.conflict = false;
  state.mfaUnavailable = true;
  await frame.getByRole("button", { name: "notification", exact: true }).first().click();
  await mfa.getByLabel("验证码").fill("123456");
  await mfa.getByRole("button", { name: "验证" }).click();
  await expect(frame.getByText(/当前账号没有可用的 MFA/)).toBeVisible();
  await expect(editor).toBeHidden();
  await expect(frame.getByText("initial-secret", { exact: false })).toBeHidden();
  await expect(frame.locator(".table-row-actions:visible").first()).toBeVisible();
  await frame
    .locator(".table-row-actions:visible")
    .first()
    .getByRole("button", { name: "删除版本", exact: true })
    .click();
  const deleteDialog = frame.getByRole("dialog", { name: "删除密钥版本", exact: true });
  const deleteBox = await deleteDialog.boundingBox();
  expect(deleteBox?.width).toBeGreaterThan(600);
  expect(deleteBox?.height).toBeGreaterThan(160);
  await deleteDialog.screenshot({
    path: "test-results/secret-management/delete-1200.png",
  });
  await deleteDialog.getByRole("button", { name: "取消", exact: true }).click();
  const stored = await frame
    .locator("body")
    .evaluate(() => JSON.stringify({ ...localStorage, ...sessionStorage }));
  expect(stored).not.toContain("initial-secret");
  expect(stored).not.toContain("changed-secret");
  const layout = await frame.locator(".grid-shell").evaluate((element) => ({
    height: element.clientHeight,
    scrollHeight: element.scrollHeight,
    pager: Boolean(element.querySelector(".vxe-pager")),
  }));
  expect(layout.height).toBeGreaterThan(300);
  expect(layout.scrollHeight).toBeLessThanOrEqual(layout.height + 2);
  expect(layout.pager).toBe(true);
});

test("folders, SSH generation and terminal approval keep private material out of issuance", async ({
  page,
}) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  page.on("console", (message) => {
    if (message.type() === "error") errors.push(message.text());
  });
  await page.setViewportSize({ width: 1350, height: 870 });
  const state = await fixture(page);
  await page.route("**/api/identity/auth/avatar", (route) => route.fulfill({ status: 204 }));
  const prefix = "生产环境/网关服务";
  const folders = [
    "生产环境",
    prefix,
    "生产环境/数据库",
    "生产环境/监控服务",
    "测试环境",
    "开发环境",
    "个人密钥",
    "归档",
  ];
  const types = [
    "apiKey",
    "ssh",
    "tls",
    "token",
    "signing",
    "apiKey",
    "ssh",
    "tls",
    "token",
    "custom",
  ];
  const names = [
    "gateway-api",
    "gateway-deploy",
    "api.gateway.example",
    "ci-runner",
    "jwt-signing",
    "监控服务-api",
    "运维登录",
    "gateway.internal",
    "服务令牌",
    "Webhook",
  ];
  const keys = names.map((name, i) => ({
    path: prefix + "/" + name,
    name,
    version: (i % 4) + 1,
    kind: types[i],
    isDirectory: false,
    deleted: false,
    expiresAt:
      i % 3 === 0
        ? null
        : new Date(Date.now() + (i === 2 ? 3 : i === 7 ? -7 : 90) * 86400000).toISOString(),
  }));
  await page.route("**/api/secrets?**", (route) => {
    const q = new URL(route.request().url()).searchParams;
    const items =
      q.get("view") === "folders"
        ? folders.map((path) => ({ path, name: path.split("/").at(-1), isDirectory: true }))
        : keys;
    return json(route, { items, total: items.length, limit: Number(q.get("limit")), offset: 0 });
  });
  const id = "111111111111111";
  const expiresAt = new Date(Date.now() + 180000).toISOString();
  await page.route("**/api/secrets/ssh-proof", (route) =>
    json(route, {
      publicKeyOpenSsh: "ssh-public",
      proofTimestampUnix: 1700000000,
      proofSignatureBase64: "proof",
      parametersJson: "{}",
      privateKey: "must-not-forward",
    }),
  );
  await page.route("**/api/identity/approvals/request", (route) =>
    json(route, { challengeId: id, bindingCode: "1234", requiredApprovals: 1, expiresAt }),
  );
  await page.route("**/api/identity/approvals/" + id, (route) =>
    json(route, { status: "Approved", approvalsCount: 1 }),
  );
  await page.route("**/api/identity/ssh/certificates", (route) =>
    json(route, {
      items: [
        {
          id,
          keyId: "gateway-deploy",
          environment: "dev",
          isRevoked: false,
          validBefore: expiresAt,
        },
      ],
    }),
  );
  let body;
  await page.route("**/api/identity/ssh/certificates/issue", (route) => {
    body = route.request().postDataJSON();
    return json(route, { certificateLine: "ssh-certificate", validBefore: expiresAt });
  });
  const frame = await openSecretManagement(page);
  await frame.getByRole("button", { name: "网关服务", exact: true }).click();
  await expect(frame.getByRole("button", { name: "gateway-deploy", exact: true })).toBeVisible();
  await expect(frame.locator(".path")).toContainText("网关服务");
  await page.screenshot({ path: "test-results/secret-management/center.png" });
  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "新建密钥" });
  await dialog.getByLabel("密钥类型").selectOption("ssh");
  await dialog.getByLabel("创建方式").selectOption({ label: "生成 SSH 密钥对" });
  await dialog.getByLabel("完整密钥路径").fill(prefix + "/test");
  await dialog.getByRole("button", { name: "创建", exact: true }).click();
  await expect(dialog).toBeHidden();
  expect(state.creates[0]).toMatchObject({
    path: prefix + "/test",
    data: {},
    material: { kind: "ssh", generate: true },
  });
  await frame.getByRole("button", { name: "新建密钥", exact: true }).click();
  await dialog.getByLabel("密钥类型").selectOption("tls");
  await dialog.getByLabel("创建方式").selectOption({ label: "生成自签证书" });
  await dialog.getByLabel("完整密钥路径").fill(prefix + "/local");
  await dialog.getByLabel("域名或 IP").fill("localhost,127.0.0.1");
  await page.screenshot({ path: "test-results/secret-management/tls.png" });
  await dialog.getByRole("button", { name: "创建", exact: true }).click();
  await expect(dialog).toBeHidden();
  expect(state.creates[1]).toMatchObject({
    data: {},
    material: { kind: "tls", generate: true, hosts: "localhost,127.0.0.1", days: 365 },
  });
  await frame.getByRole("button", { name: "SSH CA 授权" }).click();
  await expect(frame.locator(".ca-grid")).toContainText("gateway-deploy");
  await frame.getByRole("button", { name: "申请 SSH 证书" }).click();
  const apply = frame.getByRole("dialog", { name: "申请 SSH 证书" });
  await apply.getByLabel("SSH 密钥对").selectOption(prefix + "/gateway-deploy");
  await apply.getByLabel("登录账号").fill("deploy");
  await apply.getByLabel("来源网段").fill("192.0.2.1/32");
  await apply.getByRole("button", { name: "提交申请" }).click();
  await expect(apply).toContainText("mistyberry-auth approve");
  await page.screenshot({ path: "test-results/secret-management/approval.png" });
  await apply.getByRole("button", { name: "检查审批" }).click();
  await apply.getByRole("button", { name: "签发证书" }).click();
  await expect(apply.locator("textarea")).toHaveValue("ssh-certificate");
  expect(body).toEqual({
    challengeId: id,
    principals: ["deploy"],
    environment: "dev",
    ttlMinutes: 15,
    sourceAddressCidr: "192.0.2.1/32",
    publicKeyOpenSsh: "ssh-public",
    proofTimestampUnix: 1700000000,
    proofSignatureBase64: "proof",
  });
  expect(errors).toEqual([]);
});

test("master password setup, folder editing and encrypted recovery layout", async ({ page }) => {
  const state = await fixture(page);
  await page.setViewportSize({ width: 1130, height: 720 });
  const password = "fixture-master-unique";
  const recovery = "fixture-recovery-independent";
  let folder = "临时";
  const operations: string[] = [];
  await page.route("**/api/secrets/access**", (route) =>
    json(route, {
      tpmReady: false,
      activeProtectionMode: state.creates.length ? "password" : "none",
      hasUsbKey: false,
      hasMasterPassword: state.creates.length > 0,
      canUseUsbKey: false,
      canSetPassword: true,
      mfaRequired: false,
    }),
  );
  await page.route("**/api/secrets?**", (route) => {
    const q = new URL(route.request().url()).searchParams;
    const items =
      q.get("view") === "folders" && folder
        ? [{ name: folder, path: folder, isDirectory: true }]
        : [];
    return json(route, { items, total: items.length, offset: 0, limit: Number(q.get("limit")) });
  });
  await page.route(/\/api\/secrets\/(folder-rename|folder-delete|export|restore)$/, (route) => {
    const op = new URL(route.request().url()).pathname.split("/").at(-1)!;
    const body = route.request().postDataJSON();
    operations.push(op);
    if (op === "folder-rename") folder = body.name;
    if (op === "folder-delete") folder = "";
    if (op === "export" || op === "restore") {
      expect(body.masterPassword).toBe(password);
      expect(body.password).toBe(recovery);
    }
    if (op === "restore") {
      expect(body.archive).toBe("mistyberry1.fixture");
      folder = body.folder;
    }
    return json(route, { result: op === "export" ? "mistyberry1.fixture" : 1 });
  });
  const frame = await openSecretManagement(page);
  const button = (name: string) => frame.getByRole("button", { name, exact: true });
  await button("临时").click();
  const header = frame.locator(".secret-toolbar");
  expect(await header.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
  await button("编辑文件夹").click();
  await frame
    .getByRole("dialog", { name: "编辑文件夹" })
    .getByLabel("文件夹名称", { exact: true })
    .fill("重命名");
  await button("保存").click();
  await expect(button("重命名").first()).toBeVisible();
  await button("删除文件夹").click();
  await button("删除").click();
  await expect(button("重命名")).toHaveCount(0);
  await button("新建密钥").click();
  const editor = frame.getByRole("dialog", { name: "新建密钥" });
  await editor.getByLabel("密钥类型").selectOption("apiKey");
  await editor.getByLabel("创建方式").selectOption({ label: "生成随机密钥" });
  await editor.getByLabel("完整密钥路径").fill("sample");
  await editor.getByRole("button", { name: "创建", exact: true }).click();
  await frame.getByLabel("设置主密码", { exact: true }).fill(password);
  await frame.getByLabel("确认主密码").fill(password);
  await button("继续").click();
  await expect(editor).toBeHidden();
  expect(state.creates[0]?.masterPassword).toBe(password);
  await frame.getByRole("tab", { name: "保护与恢复" }).click();
  await button("导出恢复包").click();
  await frame.getByLabel("恢复包密码", { exact: true }).fill(recovery);
  await frame.getByLabel("确认恢复包密码").fill(recovery);
  await frame.getByLabel("个人主密码").fill(password);
  const download = page.waitForEvent("download");
  await button("加密并下载").click();
  expect((await download).suggestedFilename()).toMatch(/\.mistyberryvault$/);
  await button("导入恢复包").click();
  await frame.locator('input[type="file"]').setInputFiles({
    name: "test.mistyberryvault",
    mimeType: "application/octet-stream",
    buffer: Buffer.from("mistyberry1.fixture"),
  });
  await frame.getByLabel("恢复包密码", { exact: true }).fill(recovery);
  await frame.getByLabel("个人主密码").fill(password);
  await button("导入").click();
  await expect(frame.getByRole("dialog")).toBeHidden();
  await frame.getByRole("tab", { name: "个人密钥" }).click();
  await expect(button("恢复的密钥").first()).toBeVisible();
  expect(operations).toEqual(["folder-rename", "folder-delete", "export", "restore"]);
});
