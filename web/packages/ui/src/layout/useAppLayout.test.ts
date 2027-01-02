import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parse } from "vue/compiler-sfc";
import { effectScope, ref } from "vue";
import { describe, expect, it } from "vitest";
import { useAppLayout } from "./useAppLayout";
import type { AppNavItem, LayoutStorageAdapter } from "./types";

const uiSrcDir = fileURLToPath(new URL("..", import.meta.url));

function createMemoryStorage(): LayoutStorageAdapter & { data: Map<string, string> } {
  const data = new Map<string, string>();
  return {
    data,
    getItem: (key) => data.get(key) ?? null,
    setItem: (key, value) => {
      data.set(key, value);
    },
  };
}

const sampleItems: readonly AppNavItem[] = [
  { id: "hidden-first", label: "Hidden", hidden: true },
  { id: "disabled-first", label: "Disabled", disabled: true, group: "General" },
  { id: "overview", label: "Overview", icon: "lucide:activity", group: "General" },
  { id: "logs", label: "Logs", icon: "lucide:history", badge: 12, group: "General" },
  { id: "audit", label: "Audit", icon: "lucide:shield-check", disabled: true, group: "Security" },
  { id: "policies", label: "Policies", icon: "lucide:lock-keyhole", group: "Security" },
];

describe("useAppLayout", () => {
  it("filters hidden items, groups consecutive entries and selects the first enabled item", () => {
    const selected: string[] = [];
    const layout = useAppLayout({
      items: sampleItems,
      onSelect: (id) => selected.push(id),
    });

    expect(layout.visibleItems.value.map((i) => i.id)).toEqual([
      "disabled-first",
      "overview",
      "logs",
      "audit",
      "policies",
    ]);
    expect(layout.groups.value).toHaveLength(2);
    expect(layout.groups.value[0]?.label).toBe("General");
    expect(layout.groups.value[1]?.label).toBe("Security");
    expect(layout.activeId.value).toBe("overview");
    expect(layout.activeItem.value?.label).toBe("Overview");

    expect(layout.select("audit")).toBe(false);
    expect(layout.select("hidden-first")).toBe(false);
    expect(layout.activeId.value).toBe("overview");

    expect(layout.select("logs")).toBe(true);
    expect(layout.activeId.value).toBe("logs");
    expect(selected).toEqual(["logs"]);
  });

  it("supports collapsible icon-only rail, persistenceKey and narrow-window autoCollapseWidth", () => {
    const storage = createMemoryStorage();
    const collapsedChanges: boolean[] = [];
    const scope = effectScope();
    const layout = scope.run(() =>
      useAppLayout({
        items: sampleItems,
        persistenceKey: "audit-rail",
        autoCollapseWidth: 640,
        initialContainerWidth: 960,
        storage,
        onCollapsedChange: (next) => collapsedChanges.push(next),
      }),
    )!;

    expect(layout.isCollapsed.value).toBe(false);
    layout.toggleCollapsed();
    expect(layout.isCollapsed.value).toBe(true);
    expect(storage.data.get("mistyberry:layout:collapsed:audit-rail")).toBe("1");
    expect(collapsedChanges).toEqual([true]);

    // Restores persisted collapsed state in a new instance.
    const restored = useAppLayout({
      items: sampleItems,
      persistenceKey: "audit-rail",
      initialContainerWidth: 960,
      storage,
    });
    expect(restored.isCollapsed.value).toBe(true);
    restored.setCollapsed(false);
    expect(restored.isCollapsed.value).toBe(false);

    // Narrow window (< 640px) auto-collapses, then widening (>= 640px) restores user preference.
    restored.updateContainerWidth(520);
    expect(restored.autoCollapsed.value).toBe(true);
    expect(restored.isCollapsed.value).toBe(true);

    // Manual expand while narrow overrides auto-collapse until the breakpoint crosses again.
    restored.toggleCollapsed();
    expect(restored.isCollapsed.value).toBe(false);

    restored.updateContainerWidth(800);
    expect(restored.autoCollapsed.value).toBe(false);
    expect(restored.isCollapsed.value).toBe(false);
    scope.stop();
  });

  it("locks expanded state when collapsible is false", () => {
    const collapsible = ref(false);
    const layout = useAppLayout({
      items: sampleItems,
      collapsible,
      defaultCollapsed: true,
      initialContainerWidth: 400,
    });
    expect(layout.isCollapsed.value).toBe(false);
    layout.toggleCollapsed();
    expect(layout.isCollapsed.value).toBe(false);
  });

  it("supports keyboard ArrowUp/ArrowDown/ArrowLeft/ArrowRight/Home/End skipping disabled items", () => {
    const layout = useAppLayout({ items: sampleItems });
    expect(layout.activeId.value).toBe("overview");

    expect(layout.navigateByKey("ArrowDown", "vertical")?.id).toBe("logs");
    // Skips disabled "audit" and jumps to "policies".
    expect(layout.navigateByKey("ArrowDown", "vertical")?.id).toBe("policies");
    // Wraps around skipping "disabled-first" to "overview".
    expect(layout.navigateByKey("ArrowDown", "vertical")?.id).toBe("overview");
    expect(layout.navigateByKey("ArrowUp", "vertical")?.id).toBe("policies");
    expect(layout.navigateByKey("Home", "vertical")?.id).toBe("overview");
    expect(layout.navigateByKey("End", "vertical")?.id).toBe("policies");

    // Horizontal orientation ignores ArrowUp/ArrowDown and responds to ArrowLeft/ArrowRight.
    expect(layout.navigateByKey("ArrowDown", "horizontal")).toBeUndefined();
    expect(layout.navigateByKey("ArrowLeft", "horizontal")?.id).toBe("logs");
    expect(layout.navigateByKey("ArrowRight", "horizontal")?.id).toBe("policies");
  });
});

describe("SDK 1.2.0 layout and UI SFC compliance", () => {
  const sfcPaths = [
    "layout/AppSidebarLayout.vue",
    "layout/AppTopTabsLayout.vue",
    "layout/AppSplitPaneLayout.vue",
    "layout/AppSinglePageLayout.vue",
    "layout/AppContextBar.vue",
    "AppPageTransition.vue",
    "AppLoadingOverlay.vue",
    "AppLoadingState.vue",
    "SquareSwitch.vue",
    "SearchBox.vue",
    "EmptyState.vue",
  ];

  it("contains zero redundant <h1> tags, zero hardcoded colors and zero forbidden browser APIs", () => {
    for (const relPath of sfcPaths) {
      const fullPath = resolve(uiSrcDir, relPath);
      const source = readFileSync(fullPath, "utf8");
      const { descriptor, errors } = parse(source, { filename: relPath });
      expect(errors, `SFC parse errors in ${relPath}`).toEqual([]);

      const template = descriptor.template?.content ?? "";
      expect(template, `${relPath} must not render redundant <h1>`).not.toMatch(/<h1\b/i);
      expect(source, `${relPath} must not call crypto.randomUUID`).not.toContain("randomUUID");
      expect(source, `${relPath} must not call navigator.clipboard`).not.toContain(
        "navigator.clipboard",
      );

      for (const style of descriptor.styles) {
        expect(style.content, `${relPath} must not hardcode hex colors`).not.toMatch(
          /#[0-9a-fA-F]{3,8}\b/,
        );
        expect(style.content, `${relPath} must not hardcode rgb/hsl colors`).not.toMatch(
          /\b(?:rgba?|hsla?)\s*\(/,
        );
      }
    }
  });

  it("preserves accessible roles on loading, search, switch and sidebar components", () => {
    const sidebar = readFileSync(resolve(uiSrcDir, "layout/AppSidebarLayout.vue"), "utf8");
    expect(sidebar).toContain('role="tablist"');
    expect(sidebar).toContain('role="tab"');
    expect(sidebar).toContain('role="tabpanel"');
    expect(sidebar).toContain("aria-expanded");

    const overlay = readFileSync(resolve(uiSrcDir, "AppLoadingOverlay.vue"), "utf8");
    expect(overlay).toContain('role="status"');
    expect(overlay).toContain('aria-busy="true"');
    expect(overlay).toContain('aria-live="polite"');

    const searchBox = readFileSync(resolve(uiSrcDir, "SearchBox.vue"), "utf8");
    expect(searchBox).toContain('role="search"');
    expect(searchBox).toContain(":focus-within");

    const squareSwitch = readFileSync(resolve(uiSrcDir, "SquareSwitch.vue"), "utf8");
    expect(squareSwitch).toContain('role="switch"');
    expect(squareSwitch).toContain("width: 18px");
    expect(squareSwitch).toContain("height: 18px");
  });
});
