import { describe, expect, it } from "vitest";
import { loadMenuIconNames, loadMenuIconOptions, resolveMenuIcon } from "./menuIcons";

describe("shared menu icon collection", () => {
  it("provides the installed full collection and renders both prefixed and bare icon names locally", async () => {
    const names = await loadMenuIconNames();
    const options = await loadMenuIconOptions();
    expect(names.length).toBeGreaterThan(1000);
    expect(options.map((option) => option.name)).toEqual(names);
    expect(options.find((option) => option.name === "lucide:folder")?.component).toBe(
      await resolveMenuIcon("lucide:folder"),
    );
    expect(names).toContain("mistyberry:code-studio");
    expect(names).toContain("mistyberry:host-gateway");
    expect(names).toContain("mistyberry:host-ladder");
    expect(names).toContain("lucide:folder");
    expect(names).toContain("lucide:grid-2x2");
    expect(names).toContain("lucide:shield-check");
    expect(options.find((option) => option.name === "mistyberry:code-studio")?.component).toBe(
      await resolveMenuIcon("mistyberry:code-studio"),
    );
    expect(await resolveMenuIcon("lucide:shield-check")).toBe(await resolveMenuIcon("ShieldCheck"));
    expect(await resolveMenuIcon("lucide:Bot")).toBe(await resolveMenuIcon("lucide:bot"));
    expect(await resolveMenuIcon("lucide:Container")).toBe(
      await resolveMenuIcon("lucide:container"),
    );
    expect(names.some((name) => name.startsWith("lucide:") && name !== name.toLowerCase())).toBe(
      false,
    );
    expect(await resolveMenuIcon("lucide:grid-2x2")).toBe(await resolveMenuIcon("grid-2x2"));
    expect(await resolveMenuIcon("unregistered-icon")).toBeUndefined();
  });
});
