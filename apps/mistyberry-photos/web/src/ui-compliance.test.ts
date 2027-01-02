import { readdirSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { syncPhotoLocale, uiMessages } from "./messages";

const srcDir = dirname(fileURLToPath(import.meta.url));

describe("mistyberry-photos SDK 1.2.0 layout, feedback and UI compliance", () => {
  it("synchronizes desktop translator locale and formats bilingual feedback messages", () => {
    expect(syncPhotoLocale("zh-CN")).toBe(false);
    expect(uiMessages("analyzedSummary", { ok: 12, failed: 1 })).toBe("已分析 12 项，失败 1");
    expect(uiMessages("sharedWith", { name: "alice" })).toBe("已共享给 alice");

    expect(syncPhotoLocale("en-US")).toBe(true);
    expect(uiMessages("analyzedSummary", { ok: 12, failed: 1 })).toBe("Analyzed 12, failed 1");
    expect(uiMessages("sharedWith", { name: "alice" })).toBe("Shared with alice");

    syncPhotoLocale("zh-CN");
  });

  it("enforces AppSidebarLayout, zero inline alert banners, zero h1 and zero hardcoded colors", () => {
    const files = readdirSync(srcDir).filter(
      (name) =>
        (name.endsWith(".vue") || name.endsWith(".css") || name.endsWith(".ts")) &&
        !name.endsWith(".test.ts") &&
        !name.endsWith(".d.ts"),
    );
    const appSource = readFileSync(join(srcDir, "App.vue"), "utf8");
    expect(appSource).toContain("AppSidebarLayout");
    expect(appSource).toContain("#sidebar-footer");
    expect(appSource).toContain("useAppLoading");

    for (const file of files) {
      const content = readFileSync(join(srcDir, file), "utf8");
      expect(content, `${file} must not use FeedbackToast`).not.toMatch(
        /\b(FeedbackToast|useToastFeedback)\b/,
      );
      expect(content, `${file} must not call window.alert or window.confirm`).not.toMatch(
        /\bwindow\.(alert|confirm)\b/,
      );
      expect(
        content,
        `${file} must not call raw crypto.randomUUID or navigator.clipboard`,
      ).not.toMatch(/\b(crypto\.randomUUID|navigator\.clipboard)\b/);

      if (file.endsWith(".vue") || file.endsWith(".css")) {
        expect(content, `${file} must not contain redundant <h1>`).not.toMatch(/<h1[\s>]/);
        expect(content, `${file} must not contain inline role="alert" banners`).not.toContain(
          'role="alert"',
        );
        expect(content, `${file} must not contain .notice banner class`).not.toMatch(/\bnotice\b/);
        const strippedSlots = content.replace(/#[a-zA-Z][\w-]*/g, (token) =>
          /^#[0-9a-fA-F]{3,8}$/.test(token) ? token : "",
        );
        expect(strippedSlots, `${file} must not contain hardcoded hex/rgb/hsl colors`).not.toMatch(
          /#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(/,
        );
      }
    }
  });
});
