import { expect, type Page } from "@playwright/test";

export async function chooseDesktopMessage(
  page: Page,
  button: string,
  title?: string,
): Promise<void> {
  const dialog = title
    ? page.getByRole("dialog", { name: title, exact: true })
    : page.locator(".desktop-message-dialog");
  await expect(dialog).toBeVisible();
  await dialog.getByRole("button", { name: button, exact: true }).click();
  await expect(dialog).not.toBeVisible();
}
