import { expectChannelLayout } from "./helpers/channelLayout";
import { expect, test } from "@playwright/test";
import {
  notificationManagementFixture,
  openNotificationManagement,
} from "./helpers/notificationManagement";
test("channel test layout defaults to dry run and requires explicit live selection", async ({
  page,
}) => {
  const state = await notificationManagementFixture(page, ["read", "test"]);
  await page.goto("/");
  const { frame } = await openNotificationManagement(page);
  await expect(frame.getByTestId("configure-telegram")).toHaveCount(0);
  const open = frame.getByTestId("test-telegram").first();
  await open.click();
  const dialog = frame.getByRole("dialog", { name: /测试渠道/ });
  await expectChannelLayout(dialog, ["Telegram Chat ID", "测试模式"]);
  await dialog.getByLabel("Telegram Chat ID").fill("-12345");
  await dialog.getByRole("button", { name: "校验配置" }).click();
  await expect(dialog).toBeHidden();
  expect(state.writes[0]).toEqual({
    method: "POST",
    path: "/api/notification/channels/telegram/test",
    text: '{"target":"-12345","dryRun":true}',
  });
  await open.click();
  await dialog.getByLabel("Telegram Chat ID").fill("12345");
  await dialog.getByLabel(/仅校验/).uncheck();
  state.testSucceeded = false;
  await dialog.getByRole("button", { name: "发送测试消息" }).click();
  await expect(dialog.getByText("渠道不可达")).toBeVisible();
  expect(state.writes[1]?.text).toBe('{"target":"12345","dryRun":false}');
  await dialog.getByRole("button", { name: "重置" }).click();
  await expect(dialog.getByLabel(/仅校验/)).toBeChecked();
});
