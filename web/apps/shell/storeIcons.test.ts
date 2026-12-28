import { readFile } from "node:fs/promises";
import { expect, it } from "vitest";
import { renderStoreIcons } from "./storeIcons";

it("renders standalone store icons under package IDs from the desktop artwork", async () => {
  const icons = await renderStoreIcons();
  expect(icons.get("harbor-photos.svg")).toBe(
    await readFile(new URL("./src/features/packages/harbor-photos.svg", import.meta.url), "utf8"),
  );
  expect(icons.get("harbor-agent.svg")).toContain("harbor:dev-workbench");
  expect(icons.get("harbor-store.svg")).toContain("harbor:builtin-package-manager");
  expect(icons.get("local-files.svg")).toContain("harbor:local-files");
  expect(icons.get("harbor-devkit.svg")).toContain("lucide-blocks");
  expect(icons.get("notification-center.svg")).toContain("lucide-mail");
  expect(icons.get("fallback.svg")).toContain("lucide-package");
  for (const [name, svg] of icons) {
    expect(name).toMatch(/^[a-z][a-z0-9-]*\.svg$/);
    expect(svg).toMatch(/^<svg [^>]*xmlns="http:\/\/www\.w3\.org\/2000\/svg"/);
    expect(svg).not.toMatch(/<(?:script|image|foreignObject)\b|\shref=/i);
  }
});
