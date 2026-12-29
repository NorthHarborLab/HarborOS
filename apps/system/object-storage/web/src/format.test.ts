import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
  accessLevelLabel,
  bytesToMiB,
  defaultAccessLabel,
  mibToByteString,
  providerLocationSummary,
} from "./format";
import { operationMessage } from "./operationMessages";

describe("object-storage formatting helpers", () => {
  it("converts MiB and byte strings safely within bucket bounds", () => {
    expect(bytesToMiB("268435456")).toBe(256);
    expect(mibToByteString(512)).toBe(String(512 * 1024 * 1024));
    expect(mibToByteString(99999)).toBe(String(5120 * 1024 * 1024));
  });

  it("formats ACL labels and provider location summaries", () => {
    expect(defaultAccessLabel("private")).toBe("仅授权用户");
    expect(defaultAccessLabel("all-users-read")).toBe("全员只读");
    expect(accessLevelLabel("write")).toBe("仅上传（投递箱）");
    expect(
      providerLocationSummary({
        id: "1",
        key: "local",
        name: "本地",
        kind: "local",
        endpoint: null,
        region: null,
        bucket: null,
        rootPath: "/data/storage",
        forcePathStyle: true,
        accessMode: "private",
        secretReference: null,
        credentialsConfigured: true,
        enabled: true,
        createdAt: "2026-12-25T00:00:00Z",
        updatedAt: "2026-12-25T00:00:00Z",
        version: "1",
      }),
    ).toBe("/data/storage");
  });

  it("formats localized operation messages with placeholders", () => {
    expect(operationMessage("cacheCleared", 3, "12 MiB")).toContain("3");
    expect(operationMessage("deleteConfirmContent", "team-archive")).toContain("team-archive");
  });

  it("uses AppSidebarLayout + useAppFeedback with zero hardcoded colors, redundant h1, or in-page toast/banners", () => {
    const srcRoot = fileURLToPath(new URL(".", import.meta.url));
    const files: string[] = [];
    const walk = (dir: string): void => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, entry.name);
        if (entry.isDirectory()) {
          walk(full);
        } else if (!entry.name.endsWith(".test.ts")) {
          files.push(full);
        }
      }
    };
    walk(srcRoot);
    const appVue = readFileSync(resolve(srcRoot, "App.vue"), "utf8");
    expect(appVue).toContain("AppSidebarLayout");
    expect(appVue).toContain("useAppFeedback");
    expect(appVue).toContain("useAppLoading");

    const forbiddenColorPattern = /#[0-9a-fA-F]{3,8}\b|\brgba?\s*\(|\bhsla?\s*\(/;
    for (const filePath of files) {
      const content = readFileSync(filePath, "utf8");
      expect(content, `In-page FeedbackToast found in ${filePath}`).not.toContain("FeedbackToast");
      expect(content, `useToastFeedback found in ${filePath}`).not.toContain("useToastFeedback");
      expect(content, `window.alert found in ${filePath}`).not.toContain("window.alert");
      expect(content, `window.confirm found in ${filePath}`).not.toContain("window.confirm");
      if (filePath.endsWith(".vue") || filePath.endsWith(".css")) {
        expect(content, `Hardcoded color found in ${filePath}`).not.toMatch(forbiddenColorPattern);
      }
      if (filePath.endsWith(".vue")) {
        expect(content, `Redundant <h1> header found in ${filePath}`).not.toMatch(/<h1[\s>]/i);
        expect(content, `In-page role="alert" found in ${filePath}`).not.toContain('role="alert"');
      }
    }
  });
});
