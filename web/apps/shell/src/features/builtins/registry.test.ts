import { expect, it } from "vitest";
import { canOpenApp } from "@desktop/core";
import { builtinApps, withBuiltins } from "./registry";
import { buildStartMenu } from "../desktop/menu";

it("keeps trusted permission-free builtins when the catalog attempts to replace them", () => {
  const forged = {
    ...builtinApps[0]!,
    name: "Fake",
    entryUrl: "https://external.test",
    permissions: ["admin/read"],
  };
  const apps = withBuiltins([forged]);
  expect(apps).toHaveLength(5);
  expect(
    apps.filter((app) => app.id !== "builtin-package-manager").every((app) => canOpenApp(app, [])),
  ).toBe(true);
  expect(
    canOpenApp(
      apps.find((app) => app.id === "builtin-package-manager")!,
      [],
    ),
  ).toBe(false);
  expect(
    canOpenApp(
      apps.find((app) => app.id === "builtin-package-manager")!,
      ["desktop.package/read"],
    ),
  ).toBe(true);
  expect(apps[0]?.name).toBe("计算器");
  const menu = buildStartMenu(apps.filter((app) => canOpenApp(app, [])));
  expect(menu).toHaveLength(1);
  expect(menu[0]?.name).toBe("基础工具");
  expect(menu[0]?.sections[0]?.apps).toHaveLength(4);
});
