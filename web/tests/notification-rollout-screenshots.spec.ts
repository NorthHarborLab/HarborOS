import { expect, test } from "@playwright/test";
import {
  notificationManagementFixture,
  openNotificationManagement,
} from "./helpers/notificationManagement";
test("capture SMTP editor at desktop and narrow widths with fixed footer", async ({
  page,
}, info) => {
  await notificationManagementFixture(page);
  await page.goto("/");
  const { frame } = await openNotificationManagement(page);
  await frame.getByTestId("configure-email").first().click();
  const dialog = frame.getByRole("dialog", { name: /配置邮件/ });
  await expect(dialog.getByLabel("SMTP 主机")).toBeVisible();
  await dialog.screenshot({ path: info.outputPath("smtp.png") });
  await page.locator('iframe[aria-label="通知配置"]').evaluate((node) =>
    Object.assign((node as HTMLElement).style, {
      width: "390px",
      minWidth: "390px",
      maxWidth: "390px",
    }),
  );
  await expect(dialog).toHaveCSS("width", "358px");
  await expect(dialog.getByRole("button", { name: "保存" })).toBeInViewport();
  await dialog.screenshot({ path: info.outputPath("narrow.png") });
});
