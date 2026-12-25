import { expect, test } from "@playwright/test";
import { permissionFixture, openPermissions } from "./helpers/permissionManagement";
import { configurationFixture, openConfiguration } from "./helpers/configurationManagement";

for (const kind of ["roles", "parameters"] as const) {
  test(`${kind} sorting survives descending, pagination, refresh and clear`, async ({ page }) => {
    let latest: () => { page: number; resourceQuery?: unknown } | undefined;
    let open;
    let label: string;
    let field: string;
    if (kind === "roles") {
      const state = await permissionFixture(page, ["read"]);
      state.roles = Array.from({ length: 41 }, (_, i) => ({
        ...state.roles[0]!,
        id: `role-${i}`,
        name: `role-${i}`,
      }));
      latest = () => {
        const q = state.listQueries.at(-1);
        return (
          q && { ...q, resourceQuery: q.resourceQuery ? JSON.parse(q.resourceQuery) : undefined }
        );
      };
      open = () => openPermissions(page);
      label = "角色名称";
      field = "name";
    } else {
      const state = await configurationFixture(page, "parameters", ["read"]);
      state.rows = Array.from({ length: 41 }, (_, i) => ({
        ...state.rows[0]!,
        id: `parameter-${i}`,
        key: `parameter-${i}`,
      }));
      latest = () => state.queries.filter((q) => q.path.endsWith("/parameters")).at(-1);
      open = () => openConfiguration(page, "parameters");
      label = "标识";
      field = "key";
    }
    await page.goto("/");
    const { frame } = await open();
    const grid = frame
      .locator(".vxe-grid")
      .filter({ has: frame.locator(".vxe-pager") })
      .first();
    const header = grid.locator(".vxe-header--column").filter({ hasText: label, visible: true });
    const asc = header.locator(".vxe-sort--asc-btn"),
      desc = header.locator(".vxe-sort--desc-btn");
    if (kind === "parameters") {
      await expect(asc).toHaveClass(/sort--active/);
      await asc.click();
      await expect.poll(() => latest()?.resourceQuery).toMatchObject({ sort: [] });
    }
    await asc.click();
    await expect
      .poll(() => latest()?.resourceQuery)
      .toMatchObject({ sort: [{ field, direction: "asc" }] });
    await expect(asc).toHaveClass(/sort--active/);
    await grid.locator(".vxe-pager--next-btn").click();
    await expect.poll(() => latest()?.page).toBe(2);
    await expect(asc).toHaveClass(/sort--active/);
    await desc.click();
    await expect.poll(() => latest()?.page).toBe(1);
    await expect
      .poll(() => latest()?.resourceQuery)
      .toMatchObject({ sort: [{ field, direction: "desc" }] });
    await expect(desc).toHaveClass(/sort--active/);
    await frame
      .getByRole("button", {
        name: "刷新",
        exact: true,
      })
      .click();
    await expect(desc).toHaveClass(/sort--active/);
    await expect
      .poll(() => latest()?.resourceQuery)
      .toMatchObject({ sort: [{ field, direction: "desc" }] });
    await desc.click();
    await expect.poll(() => latest()?.resourceQuery).toMatchObject({ sort: [] });
    await expect(desc).not.toHaveClass(/sort--active/);
  });
}
