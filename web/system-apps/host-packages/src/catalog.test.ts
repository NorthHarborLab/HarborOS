import type { DesktopHostRepositoryPackageItem } from "@mistyberry/desktop-sdk";
import { readFile } from "node:fs/promises";
import { describe, expect, it } from "vitest";
import { orderRepositoryItems, readCatalog, repositoryQuery } from "./host-packages/catalog";

const bytes = await readFile(new URL("./host-packages/debian.json.gz", import.meta.url));
const catalog = await readCatalog(Uint8Array.from(bytes).buffer);

describe("Debian package catalog", () => {
  it("loads the shipped dictionary with software names and both summaries", () => {
    expect(catalog.size).toBeGreaterThan(60_000);
    expect(catalog.get("nginx")).toMatchObject({
      name: "NGINX",
      nameZh: "NGINX 服务器",
      summary: expect.stringContaining("web/proxy server"),
      summaryZh: expect.stringContaining("反向代理"),
      source: "reviewed",
    });
    expect(catalog.get("krb5-locales")?.summaryZh).toContain("多语言");
    expect(catalog.get("0ad")?.source).toBe("debian");
    expect(catalog.has("not-a-real-package")).toBe(false);
  });

  it("also reads HTTP-decoded JSON and keeps unlocalized packages", async () => {
    const data = [["app", "App", "App", "Summary", "", "original"]];
    const decoded = await readCatalog(new TextEncoder().encode(JSON.stringify(data)).buffer);
    expect(decoded.get("app")?.summary).toBe("Summary");
    expect(decoded.get("app")?.summaryZh).toBe("");
  });

  it("rejects non-package keys before they can enter a search expression", async () => {
    const data = [["bad|.*", "App", "App", "Summary", "", "original"]];
    await expect(
      readCatalog(new TextEncoder().encode(JSON.stringify(data)).buffer),
    ).rejects.toThrow("格式错误");
  });

  it("resolves Chinese titles and functions into exact APT name matches", () => {
    for (const input of ["NGINX 服务器", "反向代理"]) {
      const { query } = repositoryQuery(input, catalog);
      expect(new RegExp(query).test("nginx")).toBe(true);
      expect(new RegExp(query).test("random-nginx")).toBe(false);
    }
    const common = repositoryQuery("开发", catalog);
    expect(common.limited).toBe(true);
    expect(common.query.length).toBeLessThanOrEqual(128);
    expect(repositoryQuery("nginx", catalog).query).toBe("nginx");
    expect(repositoryQuery("反向代理", new Map()).query).toBe("反向代理");
  });

  it("escapes literal dots and plus signs in translated package candidates", () => {
    const data = new Map([
      [
        "a.b++",
        { name: "Tool", nameZh: "工具", summary: "demo", summaryZh: "演示", source: "reviewed" },
      ],
    ]);
    const expression = new RegExp(repositoryQuery("工具", data).query);
    expect(expression.test("a.b++")).toBe(true);
    expect(expression.test("axbb")).toBe(false);
  });

  it("ranks exact and prefix matches first without losing repository rows or install state", () => {
    const items: DesktopHostRepositoryPackageItem[] = [
      "libnginx-mod-mail",
      "nginx-full",
      "nginx",
    ].map((name) => ({
      name,
      summary: name,
      installed: name === "nginx",
      version: null,
      architecture: null,
      installedVersion: null,
    }));
    expect(orderRepositoryItems(items, "NGINX")).toEqual([items[2], items[1], items[0]]);
  });
});
