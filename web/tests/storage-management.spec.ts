import { expect, test } from "@playwright/test";
import {
  openStorageManagement,
  sampleBucket,
  storageManagementFixture,
} from "./helpers/storageManagement";

test("object-storage layout renders buckets and providers tabs cleanly", async ({ page }) => {
  const state = await storageManagementFixture(page, "object-storage");
  state.buckets = [
    sampleBucket("1920000000000000001", 1, { name: "团队归档", key: "team-archive" }),
  ];
  await page.goto("/");
  const { frame } = await openStorageManagement(page, "object-storage");
  await expect(frame.getByTestId("tab-buckets")).toBeVisible();
  await expect(frame.getByTestId("tab-providers")).toBeVisible();
  await expect(frame.getByText("团队归档")).toBeVisible();
  await frame.getByTestId("tab-providers").click();
  await expect(frame.getByText("默认本地存储")).toBeVisible();
});
