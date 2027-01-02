import { readFile } from "node:fs/promises";
import { expect, it } from "vitest";
import { renderStoreIcons } from "./storeIcons";

it("renders standalone store icons under package IDs from the desktop artwork", async () => {
  const icons = await renderStoreIcons();
  const boardSvg = await readFile(
    new URL("./src/features/packages/mistyberry-board.svg", import.meta.url),
    "utf8",
  );
  expect(icons.get("mistyberry-board.svg")).toBe(boardSvg);
  expect(boardSvg).not.toMatch(/<(?:linearGradient|radialGradient|filter)\b|\bstroke=/i);
  const mindSvg = await readFile(
    new URL("./src/features/packages/mistyberry-mind.svg", import.meta.url),
    "utf8",
  );
  expect(icons.get("mistyberry-mind.svg")).toBe(mindSvg);
  expect(mindSvg).not.toMatch(/<(?:linearGradient|radialGradient|filter)\b|\bstroke=/i);
  expect(icons.get("mistyberry-photos.svg")).toBe(
    await readFile(new URL("./src/features/packages/mistyberry-photos.svg", import.meta.url), "utf8"),
  );
  expect(icons.get("mistyberry-agent.svg")).toContain("mistyberry:dev-workbench");
  expect(icons.get("mistyberry-store.svg")).toContain("mistyberry:builtin-package-manager");
  expect(icons.get("mistyberry-browser.svg")).toContain("mistyberry:mistyberry-browser");
  expect(icons.get("local-files.svg")).toContain("mistyberry:local-files");
  expect(icons.get("mistyberry-devkit.svg")).toContain("mistyberry:mistyberry-devkit");
  expect(icons.get("notification-center.svg")).toContain("mistyberry:notification-center");
  expect(icons.get("fallback.svg")).toContain("lucide-package");
  for (const [name, svg] of icons) {
    expect(name).toMatch(/^[a-z][a-z0-9-]*\.svg$/);
    expect(svg).toMatch(/^<svg [^>]*xmlns="http:\/\/www\.w3\.org\/2000\/svg"/);
    expect(svg).not.toMatch(/<(?:script|image|foreignObject)\b|\shref=/i);
  }
});
