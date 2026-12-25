import { expect, test } from "@playwright/test";
import { auditExportId, auditFixture, openAudit } from "./helpers/auditManagement";

test("audit export completes, survives a page refresh and reports revoked export permission", async ({
  page,
}) => {
  const state = await auditFixture(page, "person");
  await page.goto("/");
  let { frame } = await openAudit(page, "person");
  await frame.getByTestId("open-audit-export").click();
  await frame
    .getByRole("dialog", { name: "选择导出字段", exact: true })
    .getByRole("button", { name: "生成导出", exact: true })
    .click();
  await frame.getByTestId("audit-tab-exports").click();
  const row = frame.locator(".vxe-body--row").filter({ hasText: auditExportId });
  await expect(row.getByText("已生成", { exact: true })).toBeVisible();
  expect(state.statusRequests).toBeGreaterThan(0);

  await page.reload();
  ({ frame } = await openAudit(page, "person"));
  await frame.getByTestId("audit-tab-exports").click();
  await expect(frame.locator(".vxe-body--row").filter({ hasText: auditExportId })).toBeVisible();

  state.optionsStatus = 403;
  await frame.getByTestId("audit-tab-records").click();
  await frame.getByTestId("open-audit-export").click();
  await expect(frame.getByText("审计导出权限已收回", { exact: true })).toBeVisible();
});
