import { describe, expect, it } from "vitest";
import {
  computeAccentForeground,
  generateSafeId,
  normalizeLocale,
  sha256Hex,
  translateMessage,
  type TranslationCatalog,
} from "./index";

describe("@harbor/app-sdk non-secure HTTP IP & i18n primitives", () => {
  it("computes standard SHA-256 hex without crypto.subtle", () => {
    expect(sha256Hex("abc")).toBe(
      "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
    );
    expect(sha256Hex("")).toBe(
      "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
    );
  });

  it("generates fixed-width hexadecimal IDs without crypto.randomUUID", () => {
    const a = generateSafeId(16);
    const b = generateSafeId(16);
    expect(a).toMatch(/^[0-9a-f]{32}$/);
    expect(b).toMatch(/^[0-9a-f]{32}$/);
    expect(a).not.toBe(b);
  });

  it("resolves bilingual i18n translations with interpolation and fallback", () => {
    const catalog: TranslationCatalog = {
      "zh-CN": {
        greeting: "你好，{name}",
        onlyZh: "仅中文条目",
      },
      "en-US": {
        greeting: "Hello, {name}",
      },
    };

    expect(normalizeLocale("en-GB")).toBe("en-US");
    expect(normalizeLocale("zh-Hans")).toBe("zh-CN");
    expect(translateMessage(catalog, "zh-CN", "greeting", { name: "Harbor" })).toBe("你好，Harbor");
    expect(translateMessage(catalog, "en-US", "greeting", { name: "Harbor" })).toBe("Hello, Harbor");
    expect(translateMessage(catalog, "en-US", "onlyZh")).toBe("仅中文条目");
  });

  it("enforces Win11 0.36 luminance threshold for accent foreground", () => {
    expect(computeAccentForeground("#0067c0")).toBe("#FFFFFF");
    expect(computeAccentForeground("#60cdff")).toBe("#000000");
  });
});
