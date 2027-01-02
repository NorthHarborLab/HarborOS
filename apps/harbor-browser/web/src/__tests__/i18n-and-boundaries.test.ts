import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it } from "vitest";
import {
  BROWSER_MESSAGES,
  createBrowserEnumDictionaries,
  t,
  type BrowserMessageKey,
} from "../i18n";

const SRC_ROOT = resolve(fileURLToPath(new URL("..", import.meta.url)));

function listProductionFiles(dir: string): string[] {
  const results: string[] = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === "__tests__") {
      continue;
    }
    const full = resolve(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...listProductionFiles(full));
    } else if (/\.(?:ts|vue|css)$/.test(entry.name)) {
      results.push(full);
    }
  }
  return results;
}

function extractPlaceholders(template: string): string[] {
  return [...template.matchAll(/\{([a-zA-Z0-9_.-]+)\}/g)].map((m) => m[1] ?? "").sort();
}

describe("i18n dictionary parity and ADR 0036 UI boundaries", () => {
  afterEach(() => {
    setDesktopLocale("zh-CN");
  });

  it("maintains 100% zh-CN and en-US key parity with matching interpolation placeholders", () => {
    const keys = Object.keys(BROWSER_MESSAGES) as BrowserMessageKey[];
    expect(keys.length).toBeGreaterThan(80);

    for (const key of keys) {
      const entry = BROWSER_MESSAGES[key];
      expect(entry["zh-CN"].trim().length, `zh-CN empty for ${key}`).toBeGreaterThan(0);
      expect(entry["en-US"].trim().length, `en-US empty for ${key}`).toBeGreaterThan(0);
      expect(
        extractPlaceholders(entry["zh-CN"]),
        `placeholder mismatch between zh-CN and en-US on ${key}`,
      ).toEqual(extractPlaceholders(entry["en-US"]));
    }
  });

  it("switches reactively between zh-CN and en-US including placeholder interpolation and EnumTag dictionaries", async () => {
    setDesktopLocale("zh-CN");
    expect(t("coBrowseTakeover")).toContain("隐私幕布");
    expect(t("downloadsQuotaSummary", { used: "12 MiB", limit: "256 MiB" })).toBe(
      "检疫区已用 12 MiB / 上限 256 MiB",
    );

    const dictionaries = createBrowserEnumDictionaries();
    const zhSec = await dictionaries.value.get("browser.security");
    expect(zhSec.items.map((item) => item.value)).toEqual([
      "https",
      "http",
      "lan-authorized",
      "anonymous-vault",
      "authenticated-vault",
    ]);

    setDesktopLocale("en-US");
    expect(t("coBrowseTakeover")).toContain("Privacy Curtain ON");
    expect(t("downloadsQuotaSummary", { used: "12 MiB", limit: "256 MiB" })).toBe(
      "Quarantine 12 MiB / 256 MiB cap",
    );

    const enCoBrowse = await dictionaries.value.get("browser.cobrowse");
    expect(enCoBrowse.items.map((item) => item.label)).toEqual([
      "Idle",
      "Mind Active",
      "Takeover · Privacy Curtain ON — Mind Blocked",
    ]);
  });

  it("enforces ADR 0036 rules: no redundant <h1>, no .banner/.alert strips, no window.alert/confirm, no hardcoded hex colors, and pure HTTP compatibility", () => {
    const files = listProductionFiles(SRC_ROOT);
    expect(files.length).toBeGreaterThan(5);

    const forbiddenInsecureCall = new RegExp(
      "\\b(?:crypto\\.random" + "UUID|navigator\\.clipboard\\.write" + "Text|crypto\\.subtle)\\b",
    );
    const forbiddenPrivateFramework = new RegExp("@" + "desktop/");

    for (const file of files) {
      const content = readFileSync(file, "utf8");
      expect(forbiddenInsecureCall.test(content), `Insecure HTTP-hostile API in ${file}`).toBe(
        false,
      );
      expect(forbiddenPrivateFramework.test(content), `Private import in ${file}`).toBe(false);
      expect(
        /\bwindow\.(?:alert|confirm|prompt)\s*\(/.test(content),
        `Native dialog in ${file}`,
      ).toBe(false);

      if (file.endsWith(".vue")) {
        expect(/<h1[\s>]/i.test(content), `Redundant <h1> header in ${file}`).toBe(false);
        expect(
          /class="[^"]*\b(?:banner|alert)\b[^"]*"/i.test(content),
          `Inline banner/alert strip in ${file}`,
        ).toBe(false);
      }

      if (file.endsWith(".css")) {
        expect(/#[0-9a-fA-F]{3,8}\b/.test(content), `Hardcoded hex color in ${file}`).toBe(false);
        expect(
          /\.(?:banner|alert)\b/.test(content),
          `Forbidden .banner/.alert class in ${file}`,
        ).toBe(false);
      }
    }
  });
});
