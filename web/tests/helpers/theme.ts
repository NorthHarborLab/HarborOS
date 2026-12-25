import type { Page } from "@playwright/test";

// Compare embedded controls with the Shell's computed colors, including translucent tokens.
export function shellColors(page: Page) {
  return page.evaluate(() => {
    const probe = document.createElement("span");
    document.body.append(probe);
    function color(token: string) {
      probe.style.backgroundColor = "var(--" + token + ")";
      return getComputedStyle(probe).backgroundColor;
    }
    try {
      return {
        canvas: color("canvas"),
        surface: color("surface"),
        muted: color("surface-muted"),
        elevated: color("surface-elevated"),
        control: color("control"),
        text: color("text"),
        success: color("success"),
        warning: color("warning"),
        accent: color("accent"),
        onAccent: color("on-accent"),
      };
    } finally {
      probe.remove();
    }
  });
}
