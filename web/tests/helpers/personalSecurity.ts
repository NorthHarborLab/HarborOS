import type { AppManifest } from "@desktop/core";
import { expect, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";
const sessionId = "257324193587204101";
export const trustedDeviceId = "257324193587204102";

export async function personalSecurityFixture(page: Page) {
  await installSession(page);
  const personalOrigin = process.env.MISTYBERRY_TEST_PERSONAL_ORIGIN;
  if (personalOrigin) {
    // Keep the fixture's public origin while testing this checkout's module,
    // without replacing a developer's existing server on port 5683.
    await page.route("http://127.0.0.1:5683/**", async (route) => {
      const source = new URL(route.request().url());
      const response = await route.fetch({
        url: new URL(source.pathname + source.search, personalOrigin).href,
      });
      await route.fulfill({ response });
    });
  }
  const app = {
    id: "personal-center",
    packageName: "@mistyberry/personal-center",
    menuId: "system",
    name: "个人中心",
    description: "个人安全",
    icon: "UserRound",
    version: "1.1.37",
    entryUrl: "http://127.0.0.1:5683/",
    protocolVersion: 1,
    permissions: [],
    optionalPermissions: [],
    personalProfile: "edit",
    selfService: true,
    defaultSize: { width: 860, height: 600 },
    minSize: { width: 560, height: 420 },
  } satisfies AppManifest;
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps.filter((item) => item.id !== app.id), app],
    }),
  );
  const account = {
    hasAvatar: false,
    mfaEnabled: false,
    mfaRequired: false,
    mfaEmergencyDisabled: false,
    displayName: "桌面测试员",
    telegramBound: false,
    telegramUsername: null as string | null,
    telegramDisplayName: null as string | null,
    telegramBoundAt: null as string | null,
    email: "tester@example.test" as string | null,
    phoneNumber: null as string | null,
    birthday: null as string | null,
  };
  const state = {
    policyWrites: [] as string[],
    items: ["info", "warning", "critical"].map((level) => ({
      level,
      inboxEnabled: true,
      emailEnabled: level === "critical",
      telegramEnabled: level !== "info",
    })),
    revoked: [] as string[],
    writes: [] as string[],
    securityWrites: [] as Array<{ path: string; body: string | null }>,
    avatarBytes: undefined as Buffer | undefined,
    account,
  };
  await page.route("**/api/identity/auth/notification-policy", (route) => {
    if (route.request().method() === "PUT") {
      state.policyWrites.push(route.request().postData() ?? "");
      state.items = (route.request().postDataJSON() as { items: typeof state.items }).items;
    }
    return json(route, { items: state.items });
  });
  await page.route("**/api/identity/auth/profile", (route) => {
    if (route.request().method() === "GET")
      return json(route, {
        id: "10000000-0000-0000-0000-000000000001",
        username: "desktop-tester",
        displayName: account.displayName,
        email: account.email,
        telegramBound: account.telegramBound,
        telegramUsername: account.telegramUsername,
        telegramDisplayName: account.telegramDisplayName,
        telegramBoundAt: account.telegramBoundAt,
        phoneNumber: account.phoneNumber,
        birthday: account.birthday,
        hasAvatar: account.hasAvatar,
      });
    const body = route.request().postDataJSON() as {
      displayName: string;
      email?: string | null;
      phoneNumber?: string | null;
      birthday?: string | null;
    };
    state.writes.push(route.request().postData() ?? "");
    Object.assign(account, body);
    return json(route, { success: true });
  });
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, {
      step: "authenticated",
      sessionId: "20000000-0000-0000-0000-000000000001",
      expiresAt: "2099-01-01T00:00:00Z",
      id: "10000000-0000-0000-0000-000000000001",
      username: "desktop-tester",
      displayName: account.displayName,
      email: account.email,
      mfaEnabled: account.mfaEnabled,
      mfaRequired: account.mfaRequired,
      mfaEmergencyDisabled: account.mfaEmergencyDisabled,
      currentSessionLimit: 3,
      passwordPolicy: { minLength: 12, maxLength: 128 },
    }),
  );
  await page.route("**/api/identity/auth/avatar", (route) => {
    const method = route.request().method();
    if (method === "GET")
      return state.avatarBytes
        ? route.fulfill({ status: 200, contentType: "image/png", body: state.avatarBytes })
        : route.fulfill({ status: 404 });
    state.securityWrites.push({ path: "/api/identity/auth/avatar", body: null });
    if (method === "PUT") state.avatarBytes = route.request().postDataBuffer() ?? undefined;
    else state.avatarBytes = undefined;
    account.hasAvatar = Boolean(state.avatarBytes);
    return json(route, { success: true });
  });
  await page.route(
    /\/api\/identity\/auth\/(password\/change|mfa\/(setup|confirm|disable|restore))$/,
    (route) => {
      const path = new URL(route.request().url()).pathname;
      state.securityWrites.push({ path, body: route.request().postData() });
      if (path.endsWith("/mfa/setup"))
        return json(route, {
          secret: "JBSWY3DPEHPK3PXP",
          otpAuthUri: "otpauth://totp/MistyBerry:test?secret=JBSWY3DPEHPK3PXP",
          recoveryCodes: ["recovery-1"],
        });
      if (path.endsWith("/mfa/disable")) account.mfaEnabled = false;
      if (path.endsWith("/mfa/confirm")) account.mfaEnabled = true;
      if (path.endsWith("/mfa/restore")) account.mfaEmergencyDisabled = false;
      return json(route, { success: true });
    },
  );
  for (const kind of ["sessions", "devices"] as const)
    await page.route(`**/api/identity/auth/${kind}?**`, (route) => {
      const url = new URL(route.request().url());
      const offset = Number(url.searchParams.get("offset"));
      const id = kind === "sessions" ? sessionId : trustedDeviceId;
      const revoked = state.revoked.includes(`/api/identity/auth/${kind}/${id}`);
      return json(route, {
        total: 21,
        items: [
          {
            id,
            revokedAt: revoked ? "2026-10-08T00:00:00Z" : null,
            ...(kind === "sessions"
              ? { sourceIp: "127.0.0.1", step: "authenticated" }
              : { name: "测试设备" }),
            createdAt: "2026-10-07T00:00:00Z",
            expiresAt: "2099-01-01T00:00:00Z",
            current: kind === "sessions" && offset === 0,
          },
        ],
      });
    });
  await page.route(/\/api\/identity\/auth\/(sessions|devices)\/[0-9]+$/, (route) => {
    expect(route.request().method()).toBe("DELETE");
    state.revoked.push(new URL(route.request().url()).pathname);
    return json(route, { success: true });
  });
  return state;
}
export async function openPersonalSecurity(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "个人中心" }).click();
  const frame = page.frameLocator('iframe[aria-label="个人中心"]');
  await expect(frame.getByTestId("personal-security")).toBeVisible({ timeout: 15_000 });
  return frame;
}
