import { expect, test } from "@playwright/test";

const backend = process.env.MISTYBERRY_TEST_BASE_URL;
const username = process.env.MISTYBERRY_TEST_USERNAME;
const password = process.env.MISTYBERRY_TEST_PASSWORD;

test("provisioned desktop identity can read its real access and inbox contracts", async ({
  request,
}) => {
  test.skip(!backend || !username || !password, "MISTYBERRY_TEST_* backend fixture is not configured");
  const login = await request.post(new URL("/api/identity/auth/login", backend).href, {
    data: { identifier: username, password },
  });
  expect(login.ok()).toBeTruthy();
  const auth = (await login.json()) as { accessToken?: unknown; step?: unknown };
  expect(auth.step).toBe("authenticated");
  expect(typeof auth.accessToken).toBe("string");
  const headers = { Authorization: `Bearer ${String(auth.accessToken)}` };
  try {
    const me = await request.get(new URL("/api/identity/auth/me", backend).href, { headers });
    expect(me.ok()).toBeTruthy();
    await expect(me.json()).resolves.toMatchObject({ username });

    const access = await request.get(new URL("/api/identity/admin/access", backend).href, {
      headers,
    });
    expect(access.ok()).toBeTruthy();
    const accessBody = (await access.json()) as { permissions?: unknown };
    expect(Array.isArray(accessBody.permissions)).toBeTruthy();

    const summary = await request.get(new URL("/api/notification/desktop/summary", backend).href, {
      headers,
    });
    expect([200, 403]).toContain(summary.status());
    if (summary.ok())
      await expect(summary.json()).resolves.toMatchObject({ cursor: expect.any(String) });

    const inbox = await request.get(
      new URL("/api/notification/desktop/messages?appId=desktop-example&limit=1", backend).href,
      { headers },
    );
    expect([200, 403]).toContain(inbox.status());
  } finally {
    const logout = await request.post(new URL("/api/identity/auth/logout", backend).href, {
      headers,
      data: {},
    });
    expect(logout.ok()).toBeTruthy();
  }
});
