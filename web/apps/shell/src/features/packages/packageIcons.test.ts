import { describe, expect, it } from "vitest";
import { builtinApps, withBuiltins } from "../builtins/registry";
import { catalogIconUrl, packageIconUrl, withPackageIcon } from "./packageIcons";

describe("Board artwork in the Shell and Software Center", () => {
  const id = "mistyberry-board";
  const app = { ...builtinApps[0]!, id, icon: "lucide:kanban" };

  it("uses the dedicated SVG artwork for lucide:kanban, mistyberry:mistyberry-board and icon.svg", () => {
    const src = packageIconUrl(id, "lucide:kanban");
    expect(src).toBeTruthy();
    expect(packageIconUrl(id, "mistyberry:mistyberry-board")).toBe(src);
    expect(packageIconUrl(id, "icon.svg")).toBe(src);
    expect(withBuiltins([app]).find((entry) => entry.id === id)?.iconUrl).toBe(src);
    expect(
      catalogIconUrl({
        appId: id,
        sourceId: "local-default",
        version: "0.2.0",
        iconUrl: "/store-icons/mistyberry-board.svg",
      }),
    ).toBe("/store-icons/mistyberry-board.svg");
  });

  it("leaves other apps and custom icon choices untouched", () => {
    expect(packageIconUrl("another-app", "lucide:kanban")).toBeUndefined();
    expect(packageIconUrl("another-app", "icon.svg")).toBeUndefined();
    expect(packageIconUrl(id, "lucide:clipboard-list")).toBeUndefined();
    const custom = { ...app, iconUrl: "https://example.test/packages/mistyberry-board/0.2.0/icon.svg" };
    expect(withPackageIcon(custom)).toBe(custom);
  });
});

describe("Photos artwork in the Shell and Software Center", () => {
  const id = "mistyberry-photos";
  const app = { ...builtinApps[0]!, id, icon: "mistyberry:mistyberry-photos" };

  it("uses the same artwork for an old package, a new release and installed Photos", () => {
    const src = packageIconUrl(id, app.icon);
    expect(src).toBeTruthy();
    expect(packageIconUrl(id, "lucide:images")).toBe(src);
    expect(withBuiltins([app]).find((entry) => entry.id === id)?.iconUrl).toBe(src);
  });

  it("leaves other apps and custom icon choices untouched", () => {
    expect(packageIconUrl("another-app", "lucide:images")).toBeUndefined();
    expect(packageIconUrl(id, "lucide:camera")).toBeUndefined();
    const custom = { ...app, iconUrl: "https://example.test/packages/mistyberry-photos/1/photo.svg" };
    expect(withPackageIcon(custom)).toBe(custom);
  });
});

describe("MistyBerry Mind artwork in the Shell and Software Center", () => {
  const id = "mistyberry-mind";
  const app = { ...builtinApps[0]!, id, icon: "mistyberry:mistyberry-mind" };

  it("resolves dedicated geometric SVG artwork for mistyberry:mistyberry-mind, lucide:sparkles and icon.svg", () => {
    const src = packageIconUrl(id, "mistyberry:mistyberry-mind");
    expect(src).toBeTruthy();
    expect(packageIconUrl(id, "lucide:sparkles")).toBe(src);
    expect(packageIconUrl(id, "icon.svg")).toBe(src);
    expect(withBuiltins([app]).find((entry) => entry.id === id)?.iconUrl).toBe(src);
    expect(
      catalogIconUrl({
        appId: id,
        sourceId: "local-default",
        version: "0.1.0",
        iconUrl: "/store-icons/mistyberry-mind.svg",
      }),
    ).toBe("/store-icons/mistyberry-mind.svg");
  });
});

describe("catalog icon URLs", () => {
  const pkg = { appId: "mistyberry-photos", sourceId: "local-default", version: "1.0.0+build" };
  const proxy = "/api/system/apps/sources/local-default/icon/mistyberry-photos?version=1.0.0%2Bbuild";
  it.each([proxy, "/store-icons/mistyberry-photos.svg", "/store-icons/fallback.svg"])(
    "accepts the exact proxy or Shell URL %s",
    (iconUrl) => expect(catalogIconUrl({ ...pkg, iconUrl })).toBe(iconUrl),
  );

  it.each([
    null,
    "https://repository.test/icon.png",
    "//repository.test/icon.png",
    "data:image/svg+xml,<svg/>",
    "/store-icons/../icon.svg",
    "/store-icons/mistyberry-code.svg",
    proxy.replace("local-default", "other"),
    proxy.replace("mistyberry-photos", "other"),
    proxy.replace("1.0.0", "2.0.0"),
    proxy + "&url=https://repository.test",
  ])("rejects other destinations and mismatched identities %s", (iconUrl) => {
    expect(catalogIconUrl({ ...pkg, iconUrl })).toBeUndefined();
  });
});
