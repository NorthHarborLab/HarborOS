import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

describe("local-files mount name layout, ignore rules, and sorting", () => {
  it("places mount badges on a wrapped row so volume names never truncate to a single character", () => {
    const vue = readFileSync(resolve(import.meta.dirname, "LocalFileMountsView.vue"), "utf8");
    const css = readFileSync(resolve(import.meta.dirname, "local-files.css"), "utf8");

    expect(vue).toContain(':title="bucket.name"');
    expect(vue).toContain(':title="item.mount.name"');
    expect(vue).not.toContain("lf-mount-tile-name-row");
    expect(css).toMatch(/\.lf-mount-tile-name\s*\{[\s\S]*?white-space:\s*normal;/);
    expect(css).toMatch(/\.lf-mount-tile-tags\s*\{[\s\S]*?flex-wrap:\s*wrap;/);
  });

  it("renders gitignore-style index ignore controls in LocalFileIndexModal", () => {
    const modal = readFileSync(resolve(import.meta.dirname, "LocalFileIndexModal.vue"), "utf8");
    expect(modal).toContain('data-testid="local-file-index-ignore-rules"');
    expect(modal).toContain('data-testid="local-file-index-respect-gitignore"');
    expect(modal).toContain('data-testid="local-file-index-save-ignore"');
    expect(modal).toContain('data-testid="local-file-index-save-rescan"');
    expect(modal).toContain("已忽略");
  });

  it("enables sortable name, type, size, and modifiedAt columns plus grid sort controls", () => {
    const app = readFileSync(resolve(import.meta.dirname, "LocalFilesApp.vue"), "utf8");
    expect(app).toContain("sortConfig:");
    expect(app).toContain('field: "name", title: "名称", minWidth: 220, sortable: true');
    expect(app).toContain('field: "extension", title: "类型", width: 138, sortable: true');
    expect(app).toContain('field: "sizeBytes"');
    expect(app).toContain('data-testid="local-file-grid-sort"');
    expect(app).toContain("localUpdateIndexIgnoreRules");
  });
});
