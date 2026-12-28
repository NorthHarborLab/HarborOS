import { describe, expect, it } from "vitest";
import { builtinApps, withBuiltins } from "../builtins/registry";
import { packageIconUrl, withPackageIcon } from "./packageIcons";

describe("Photos artwork in the Shell and Software Center", () => {
  const id = "harbor-photos";
  const app = { ...builtinApps[0]!, id, icon: "harbor:harbor-photos" };

  it("uses the same artwork for an old package, a new release and installed Photos", () => {
    const src = packageIconUrl(id, app.icon);
    expect(src).toBeTruthy();
    expect(packageIconUrl(id, "lucide:images")).toBe(src);
    expect(withBuiltins([app]).find((entry) => entry.id === id)?.iconUrl).toBe(src);
  });

  it("leaves other apps and custom icon choices untouched", () => {
    expect(packageIconUrl("another-app", "lucide:images")).toBeUndefined();
    expect(packageIconUrl(id, "lucide:camera")).toBeUndefined();
    const custom = { ...app, iconUrl: "https://example.test/packages/harbor-photos/1/photo.svg" };
    expect(withPackageIcon(custom)).toBe(custom);
  });
});
