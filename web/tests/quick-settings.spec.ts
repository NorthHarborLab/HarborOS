import { expect, test } from "@playwright/test";
import { installSession, json } from "./helpers/session";

for (const themeMode of ["light", "dark"]) {
  test(`layout 主机快捷设置在${themeMode}模式下管理声音与无线网络`, async ({ page }) => {
    await installSession(page);
    await page.route("**/api/identity/auth/desktop-preferences", (route) =>
      json(route, {
        themeMode,
        accentColor: "#2674df",
        wallpaperId: "aurora",
        backgroundColor: "#12243b",
        shortcutAppIds: [],
        version: 1,
      }),
    );
    await page.route("**/api/identity/admin/access**", (route) =>
      json(route, {
        permissions: ["host.wifi", "host.audio"].map((resource) => ({
          resource,
          actions: ["read", "manage"],
        })),
        isHighestAdministrator: false,
      }),
    );
    await page.route("**/api/identity/auth/sudo/status", (route) =>
      json(route, {
        elevated: true,
        elevatedUntil: null,
        remainingSeconds: 900,
        allowSudo: true,
        hostAgentConnected: true,
        isSuperAdmin: false,
        requireMfa: false,
      }),
    );
    const sound = { volume: 38, muted: false };
    await page.route("**/api/host/desktop/audio", (route) => {
      if (route.request().method() === "POST") Object.assign(sound, route.request().postDataJSON());
      return json(route, sound);
    });
    const ap = {
      device: "wlan0",
      bssid: "00:11:22:33:44:55",
      ssid: "MistyBerry:Guest",
      security: "WPA2",
      signal: 78,
      connected: false,
    };
    const changes: string[] = [];
    const secret = crypto.randomUUID();
    await page.route("**/api/host/desktop/wifi**", (route) => {
      if (route.request().method() === "POST") {
        const body = route.request().postDataJSON();
        expect(body).toMatchObject({ device: ap.device, bssid: ap.bssid });
        changes.push(body.operation);
        expect(body.password === (body.operation === "connect" ? secret : undefined)).toBe(true);
        ap.connected = body.operation === "connect";
      }
      return json(route, { enabled: true, networks: [ap] });
    });
    await page.goto("/");
    const trigger = page.getByRole("button", { name: "主机快捷设置" });
    await expect(page.getByRole("button", { name: "桌面偏好同步状态" })).toHaveCount(0);
    await trigger.click();
    const dialog = page.getByRole("dialog", { name: "主机快捷设置" });
    await expect(page.locator("html")).toHaveAttribute("data-theme", themeMode);
    await expect(dialog).toBeInViewport({ ratio: 1 });
    await dialog.getByRole("button", { name: "静音", exact: true }).click();
    await expect(dialog.getByText("已静音 · 38%")).toBeVisible();
    await dialog.getByRole("button", { name: "取消静音" }).click();
    const slider = dialog.getByRole("slider");
    await expect(slider).toBeEnabled();
    await slider.press("ArrowRight");
    await expect.poll(() => sound.volume).toBe(39);
    await dialog.getByRole("button", { name: "连接", exact: true }).click();
    const join = page.getByRole("dialog", { name: "连接 Wi-Fi", exact: true });
    await expect(join.getByLabel("Wi-Fi 密码")).toBeVisible();
    await join.getByLabel("Wi-Fi 密码").fill(secret);
    await join.getByRole("button", { name: "连接", exact: true }).click();
    await expect(dialog.getByText(/已连接/)).toBeVisible();
    await page.reload();
    await trigger.click();
    await expect(slider).toHaveValue("39");
    const radio = dialog.getByRole("switch", { name: "Wi-Fi" });
    await expect(radio).toBeChecked();
    await radio.press("Space");
    const turnOff = page.getByRole("dialog", { name: "关闭 Wi-Fi", exact: true });
    await expect(turnOff.getByText(/主机将断开所有 Wi-Fi 连接/)).toBeVisible();
    await turnOff.getByRole("button", { name: "取消", exact: true }).click();
    await expect(turnOff).toBeHidden();
    await expect(radio).toBeChecked();
    expect(changes).toEqual(["connect"]);
    await dialog.getByRole("button", { name: "断开连接" }).click();
    const leave = page.getByRole("dialog", { name: "断开连接 Wi-Fi" });
    await leave.getByRole("button", { name: "断开连接", exact: true }).click();
    await expect(dialog.getByText("未连接")).toBeVisible();
    expect(changes).toEqual(["connect", "disconnect"]);
    await expect(leave).toBeHidden();
    await expect(dialog).toBeFocused();
    await page.keyboard.press("Escape");
    await expect(dialog).toBeHidden();
    await expect(trigger).toBeFocused();
  });
}

test("layout 快捷设置隔离设备错误和只读权限", async ({ page }) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      permissions: [
        { resource: "host.audio", actions: ["read"] },
        { resource: "host.wifi", actions: ["read"] },
      ],
      isHighestAdministrator: false,
    }),
  );
  await page.route("**/api/host/desktop/audio", (route) =>
    json(route, { volume: 12, muted: true }),
  );
  await page.route("**/api/host/desktop/wifi**", (route) =>
    json(route, { code: "wifi_failed", message: "无线网络暂时不可用" }, 503),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "主机快捷设置" }).click();
  const dialog = page.getByRole("dialog", { name: "主机快捷设置" });
  await expect(dialog.getByRole("alert")).toHaveText("无线网络暂时不可用");
  await expect(dialog.getByRole("slider")).toHaveValue("12");
  await expect(dialog.getByRole("slider")).toBeDisabled();
  await expect(dialog.getByRole("button", { name: "取消静音" })).toBeDisabled();
  await page.route("**/api/host/desktop/wifi**", (route) =>
    json(route, { enabled: true, networks: [] }),
  );
  await dialog.getByRole("button", { name: "刷新设备状态" }).click();
  await expect(dialog.getByText("未连接")).toBeVisible();
  await expect(dialog.getByRole("switch", { name: "Wi-Fi" })).toBeDisabled();
  await page.getByRole("button", { name: "日期和时间" }).click();
  await expect(dialog).toBeHidden();
});

test("layout Wi-Fi 可开启、关闭和重新开启，扫描失败后仍可关闭", async ({ page }) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      permissions: [{ resource: "host.wifi", actions: ["read", "manage"] }],
      isHighestAdministrator: false,
    }),
  );
  await page.route("**/api/identity/auth/sudo/status", (route) =>
    json(route, {
      elevated: true,
      elevatedUntil: null,
      remainingSeconds: 900,
      allowSudo: true,
      hostAgentConnected: true,
      isSuperAdmin: false,
      requireMfa: false,
    }),
  );
  let attempts = 0;
  let enabled = false;
  await page.route("**/api/host/desktop/wifi**", (route) => {
    if (route.request().method() === "POST") {
      expect(route.request().postDataJSON()).toEqual({ operation: enabled ? "disable" : "enable" });
      if (++attempts === 1)
        return json(route, { code: "wifi_busy", message: "无线网络正在变更" }, 409);
      enabled = !enabled;
    } else if (enabled && route.request().url().includes("scan=true")) {
      return json(route, { code: "wifi_failed", message: "扫描失败" }, 503);
    }
    return json(route, { enabled, networks: [] });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "主机快捷设置" }).click();
  const panel = page.getByRole("dialog", { name: "主机快捷设置" });
  await expect(panel.getByRole("slider")).toHaveCount(0);
  const radio = panel.getByRole("switch", { name: "Wi-Fi" });
  await expect(radio).toHaveCount(1);
  await expect(panel.getByRole("button", { name: /开启 Wi-Fi|关闭 Wi-Fi/ })).toHaveCount(0);
  await expect(radio).not.toBeChecked();
  await radio.click();
  const confirm = page.getByRole("dialog", { name: "开启 Wi-Fi" });
  await expect(confirm).toBeVisible();
  expect(attempts).toBe(0);
  await confirm.getByRole("button", { name: "开启", exact: true }).click();
  await expect(confirm.getByRole("alert")).toHaveText("无线网络正在变更");
  await confirm.getByRole("button", { name: "开启", exact: true }).click();
  await expect(panel.getByText("未找到附近的网络")).toBeVisible();
  await panel.getByRole("button", { name: "刷新设备状态" }).click();
  await expect(panel.getByRole("alert")).toHaveText("扫描失败");
  await expect(radio).toBeChecked();
  await panel.getByText("已开启", { exact: true }).click();
  const turnOff = page.getByRole("dialog", { name: "关闭 Wi-Fi", exact: true });
  expect(attempts).toBe(2);
  await turnOff.getByRole("button", { name: "关闭 Wi-Fi", exact: true }).click();
  await expect(turnOff).toBeHidden();
  await expect(panel.getByText("已关闭")).toBeVisible();
  await page.reload();
  await page.getByRole("button", { name: "主机快捷设置" }).click();
  await expect(panel.getByText("已关闭")).toBeVisible();
  await expect(radio).not.toBeChecked();
  await radio.click();
  await confirm.getByRole("button", { name: "开启", exact: true }).click();
  await expect(radio).toBeChecked();
  await expect(radio).toBeEnabled();
  expect(attempts).toBe(4);
});

test("layout 无无线网卡时仅显示声音，重新检测到关闭的网卡后保留开关", async ({ page }) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      permissions: ["host.wifi", "host.audio"].map((resource) => ({
        resource,
        actions: ["read", "manage"],
      })),
      isHighestAdministrator: false,
    }),
  );
  await page.route("**/api/host/desktop/audio", (route) =>
    json(route, { volume: 36, muted: false }),
  );
  let present = false;
  await page.route("**/api/host/desktop/wifi**", (route) =>
    present
      ? json(route, { enabled: false, networks: [] })
      : json(route, { code: "wifi_missing", message: "未检测到无线网卡" }, 503),
  );
  await page.goto("/");
  const trigger = page.getByRole("button", { name: "主机快捷设置" });
  await expect(trigger).toHaveAttribute("aria-label", "主机快捷设置，音量 36%");
  await expect(trigger.locator("svg")).toHaveCount(1);
  await trigger.click();
  const panel = page.getByRole("dialog", { name: "主机快捷设置" });
  const refresh = panel.getByRole("button", { name: "刷新设备状态" });
  await expect(refresh).toBeEnabled();
  await expect(panel.getByText("声音")).toBeVisible();
  await expect(panel.getByRole("slider")).toHaveValue("36");
  await expect(panel.getByRole("switch")).toHaveCount(0);
  await expect(panel.getByRole("alert")).toHaveCount(0);
  await expect(panel).not.toContainText("Wi-Fi");
  present = true;
  await refresh.click();
  await expect(trigger.locator("svg")).toHaveCount(2);
  await expect(panel.getByRole("switch", { name: "Wi-Fi" })).toBeEnabled();
  await expect(panel.getByText("已关闭")).toBeVisible();
  present = false;
  await refresh.click();
  await expect(panel.getByRole("switch")).toHaveCount(0);
  await expect(panel.getByRole("slider")).toBeEnabled();
  await expect(trigger).toHaveAttribute("aria-label", "主机快捷设置，音量 36%");
});

test("layout 仅有无线权限且网卡移除时收起面板并隐藏空入口", async ({ page }) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      permissions: [{ resource: "host.wifi", actions: ["read"] }],
      isHighestAdministrator: false,
    }),
  );
  let present = true;
  await page.route("**/api/host/desktop/wifi**", (route) =>
    present
      ? json(route, { enabled: true, networks: [] })
      : json(route, { code: "wifi_missing", message: "未检测到无线网卡" }, 503),
  );
  await page.goto("/");
  const trigger = page.getByRole("button", { name: "主机快捷设置" });
  await trigger.click();
  const panel = page.getByRole("dialog", { name: "主机快捷设置" });
  await expect(panel.getByText("未找到附近的网络")).toBeVisible();
  present = false;
  await panel.getByRole("button", { name: "刷新设备状态" }).click();
  await expect(panel).toBeHidden();
  await expect(trigger).toHaveCount(0);
  await page.getByRole("button", { name: "日期和时间" }).click();
});
