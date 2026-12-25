import { expect, test } from "@playwright/test";
import { openPersonalSecurity, personalSecurityFixture } from "./helpers/personalSecurity";

test("personal details save, refresh, preserve on name-only edits and explicitly clear", async ({
  page,
}) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  await dialog.getByLabel("手机号（选填）").fill("+8613800138000");
  await dialog.getByLabel("生日（选填）").fill("2000-02-29");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(frame.getByText("+8613800138000", { exact: true })).toBeVisible();
  await expect(frame.getByText("2000 / 02 / 29", { exact: true })).toBeVisible();
  expect(JSON.parse(state.writes[0]!)).toEqual({
    displayName: "桌面测试员",
    phoneNumber: "+8613800138000",
    birthday: "2000-02-29",
  });
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.getByText("+8613800138000", { exact: true })).toBeVisible();
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  await dialog.getByLabel("显示名称").fill("只修改名称");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.writes.length).toBe(2);
  expect(JSON.parse(state.writes[1]!)).toEqual({ displayName: "只修改名称" });
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  await expect(dialog.getByLabel("手机号（选填）")).toHaveValue("+8613800138000");
  await dialog.getByLabel("手机号（选填）").fill("");
  await dialog.getByLabel("生日（选填）").fill("");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.writes.length).toBe(3);
  expect(JSON.parse(state.writes[2]!)).toEqual({
    displayName: "只修改名称",
    phoneNumber: null,
    birthday: null,
  });
  await expect(frame.getByText("未设置（选填）", { exact: true })).toHaveCount(2);
});

test("personal details reject invalid input and reset or cancel to opening snapshot", async ({
  page,
}) => {
  const state = await personalSecurityFixture(page);
  state.account.phoneNumber = "13800138000";
  state.account.birthday = "1990-01-01";
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  await dialog.getByLabel("手机号（选填）").fill("invalid");
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeDisabled();
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(dialog.getByLabel("手机号（选填）")).toHaveValue("13800138000");
  const birthday = dialog.getByLabel("生日（选填）");
  await birthday.fill("9999-12-31");
  await birthday.blur();
  await expect(birthday).toHaveValue("1990-01-01");
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  await expect(dialog.getByLabel("生日（选填）")).toHaveValue("1990-01-01");
  expect(state.writes).toEqual([]);
});

test("personal profile layout has six fields, clear navigation and separate account security", async ({
  page,
}) => {
  await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await expect(frame.locator(".personal-fields > div")).toHaveCount(6);
  await expect(frame.getByRole("button", { name: "个人资料", exact: true })).toHaveAttribute(
    "aria-current",
    "page",
  );
  await expect(frame.getByRole("button", { name: "修改密码", exact: true })).toHaveCount(0);
  await frame.getByRole("button", { name: "管理账号安全", exact: true }).click();
  await expect(frame.getByRole("button", { name: "账号安全", exact: true })).toHaveAttribute(
    "aria-current",
    "page",
  );
  await expect(frame.getByRole("button", { name: "修改密码", exact: true })).toBeVisible();
  await expect(frame.getByRole("button", { name: "管理 MFA", exact: true })).toBeVisible();
});
test("contact and policy layout validates edits, resets and reloads all nine switches", async ({
  page,
}) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "编辑资料" }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料" });
  await expect(dialog.getByLabel(/Telegram Chat ID/)).toHaveCount(0);
  await expect
    .poll(() =>
      dialog.locator(".personal-details-form").evaluate((form) => {
        const [name, email, phone, birthday, avatar] = Array.from(
          form.querySelectorAll("label > input, .calendar-input"),
          (input) => input.getBoundingClientRect(),
        );
        return (
          !!name &&
          !!email &&
          !!phone &&
          !!birthday &&
          !!avatar &&
          name.left === email.left &&
          name.right === phone.right &&
          email.top === phone.top &&
          birthday.top === avatar.top &&
          birthday.left === email.left &&
          avatar.left === phone.left &&
          [name, email, phone, birthday, avatar].every((box) => box.height === 34)
        );
      }),
    )
    .toBe(true);
  await dialog.getByLabel(/电子邮箱/).fill("bad");
  const save = dialog.getByRole("button", { name: "保存" });
  await expect(save).toBeDisabled();
  await dialog.getByLabel(/电子邮箱/).fill("ops@example.com");
  await save.click();
  await expect(dialog).toBeHidden();
  expect(JSON.parse(state.writes[0]!)).toEqual({
    displayName: "桌面测试员",
    email: "ops@example.com",
  });
  await frame.getByRole("button", { name: "通知策略" }).click();
  const panel = frame.getByRole("region", { name: "通知策略" });
  await expect(panel.getByText("未绑定机器人")).toBeVisible();
  await expect(panel.getByText("ops@example.com")).toBeVisible();
  await expect(panel.getByRole("checkbox")).toHaveCount(9);
  const toggle = panel.getByRole("checkbox", { name: "普通通知 邮件" });
  await expect(toggle).toHaveCSS("width", "18px");
  await expect(toggle).toHaveCSS("height", "18px");
  await toggle.check();
  await panel.getByRole("button", { name: "重置" }).click();
  await expect(toggle).not.toBeChecked();
  await toggle.check();
  await panel.getByRole("button", { name: "保存" }).click();
  await expect(panel.getByRole("status")).toHaveText("通知策略已保存");
  expect(JSON.parse(state.policyWrites[0]!)).toEqual({ items: state.items });
  expect(state.items[0]?.emailEnabled).toBe(true);
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(toggle).toBeChecked();
});
