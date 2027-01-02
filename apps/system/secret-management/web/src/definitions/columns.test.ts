import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it } from "vitest";
import { kindLabel, secretColumns, secretStatusCode, status } from "./columns";
import type { SecretRow } from "./types";

afterEach(() => {
  setDesktopLocale("zh-CN");
});

function row(overrides: Partial<SecretRow> = {}): SecretRow {
  return {
    path: "prod/api",
    name: "api",
    isDirectory: false,
    deleted: false,
    protectionMode: "tpm2",
    version: 1,
    ...overrides,
  };
}

describe("secret columns and status helpers", () => {
  it("computes locale-independent status codes and localized labels", () => {
    const now = Date.parse("2026-10-01T00:00:00Z");
    expect(secretStatusCode(row({ deleted: true }), now)).toBe("deleted");
    expect(secretStatusCode(row({ expiresAt: "2026-09-30T00:00:00Z" }), now)).toBe("expired");
    expect(secretStatusCode(row({ expiresAt: "2026-10-05T00:00:00Z" }), now)).toBe("expiring");
    expect(secretStatusCode(row({ expiresAt: "2026-11-01T00:00:00Z" }), now)).toBe("valid");

    expect(status(row({ expiresAt: "2026-10-05T00:00:00Z" }), now)).toBe("即将到期");
    setDesktopLocale("en-US");
    expect(status(row({ expiresAt: "2026-10-05T00:00:00Z" }), now)).toBe("Expiring Soon");
  });

  it("switches column titles and kind labels between zh-CN and en-US", () => {
    expect(secretColumns().map((col) => col.title)).toEqual([
      "名称",
      "类型",
      "版本",
      "到期时间",
      "状态",
      "操作",
    ]);
    expect(kindLabel("ssh")).toBe("SSH 连接密钥");

    setDesktopLocale("en-US");
    expect(secretColumns().map((col) => col.title)).toEqual([
      "Name",
      "Type",
      "Version",
      "Expires",
      "Status",
      "Actions",
    ]);
    expect(kindLabel("ssh")).toBe("SSH Key");
  });
});
