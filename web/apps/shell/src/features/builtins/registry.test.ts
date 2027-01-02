import { describe, expect, it } from "vitest";
import { canOpenApp, parseConfig } from "@desktop/core";
import { builtinApps, parseDesktopApps, withBuiltins } from "./registry";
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

describe("software center catalog version", () => {
  const shell = "http://desktop.test:81";
  const packages = "http://desktop.test:82";
  const preview = "http://desktop.test:83";
  const config = parseConfig(
    { osName: "MistyBerry", packageOrigin: packages, devPreviewOrigin: preview },
    shell,
  );
  const builtin = builtinApps.find((app) => app.id === "builtin-package-manager")!;
  const store = {
    id: "mistyberry-store",
    kind: "system",
    category: "system",
    name: "Software Center",
    description: "Package description",
    icon: "mistyberry:app-store",
    version: "1.1.0",
    entryUrl: `${packages}/packages/mistyberry-store/1.1.0/index.html`,
    protocolVersion: 1,
    permissions: [],
    mbpkgBackend: null,
    navigation: { visible: false, sort: 20, categories: [] },
    defaultSize: { width: 1180, height: 760 },
    minSize: { width: 820, height: 540 },
  };
  function manager(payload: unknown, permissions = ["desktop.package/read"], source = config) {
    return parseDesktopApps(payload, source, shell, permissions).find(
      (app) => app.id === builtin.id,
    );
  }

  it("copies only the active version from the system package without changing the registry", () => {
    expect(manager({ items: [store] })).toEqual({ ...builtin, version: "1.1.0" });
    const updated = {
      ...store,
      enabled: true,
      version: "1.2.3-rc.1",
      entryUrl: `${packages}/packages/mistyberry-store/1.2.3-rc.1/index.html`,
    };
    expect(manager({ apps: [updated], items: [store] })).toEqual({
      ...builtin,
      version: updated.version,
    });
    expect(manager({ apps: [], items: [updated] })).toBe(builtin);
    expect(builtin.version).toBe("1.0.0");
  });

  it("keeps the original permission and fallback when the user cannot see the package", () => {
    expect(manager({ apps: [store] }, [])).toBe(builtin);
    expect(manager({ apps: [{ ...store, permissions: ["other/read"] }] })).toBe(builtin);
    expect(
      manager({ apps: [store] }, undefined, { ...config, catalogUrl: `${preview}/catalog` }),
    ).toBe(builtin);
    expect(canOpenApp(builtin, [])).toBe(false);
  });

  it.each([
    { kind: "package" },
    { kind: undefined },
    { enabled: false },
    { mbpkgBackend: true },
    { navigation: { ...store.navigation, visible: true } },
    { entryUrl: `${preview}/packages/mistyberry-store/1.1.0/index.html` },
    { entryUrl: `${packages}/packages/another/1.1.0/index.html` },
    { version: "9.9.9" },
    { id: "builtin-package-manager" },
  ])("rejects an untrusted store version for %o", (change) => {
    expect(manager({ apps: [{ ...store, ...change }] })).toBe(builtin);
  });
});
