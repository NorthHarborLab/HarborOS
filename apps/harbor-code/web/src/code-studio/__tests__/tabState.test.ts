import { describe, expect, it } from "vitest";
import type { DesktopDevEditorFile } from "@harbor/dev-editor/definitions/types";
import {
  applyConflictDetected,
  applyDiskReload,
  applyWriteSuccess,
  buildTabDisambiguatedLabels,
  createTabFromFile,
  hasAnyDirtyTab,
  isEditorConflictError,
  makeTabKey,
  remapTabsAfterRename,
  selectNextActiveTabKey,
  updateTabContent,
  updateTabLineEnding,
} from "@harbor/dev-editor/helpers/tabState";

function makeSampleFile(overrides: Partial<DesktopDevEditorFile> = {}): DesktopDevEditorFile {
  return {
    rootPath: "/srv/workspace/demo",
    relativePath: "src/app.ts",
    name: "app.ts",
    language: "typescript",
    content: "export const version = 1;\n",
    etag: "etag-v1",
    lineEnding: "lf",
    sizeBytes: 26,
    isBinary: false,
    isTooLarge: false,
    readOnly: false,
    gitStatus: "M",
    updatedAt: "2026-12-20T00:00:00Z",
    ...overrides,
  };
}

describe("code-studio multi-tab state machine, dirty tracking and 409 conflict lifecycle", () => {
  it("tracks dirty state across content and line-ending changes and resets when reverted", () => {
    const tab = createTabFromFile(makeSampleFile());
    expect(tab.dirty).toBe(false);
    expect(hasAnyDirtyTab([tab])).toBe(false);

    const edited = updateTabContent(tab, "export const version = 2;\n");
    expect(edited.dirty).toBe(true);
    expect(hasAnyDirtyTab([edited])).toBe(true);

    const reverted = updateTabContent(edited, "export const version = 1;\n");
    expect(reverted.dirty).toBe(false);

    const crlfSwitched = updateTabLineEnding(reverted, "crlf");
    expect(crlfSwitched.dirty).toBe(true);
    expect(crlfSwitched.lineEnding).toBe("crlf");
  });

  it("keeps binary and oversized read-only files immune to dirty mutations", () => {
    const binaryTab = createTabFromFile(
      makeSampleFile({
        relativePath: "assets/logo.png",
        name: "logo.png",
        content: "",
        isBinary: true,
        readOnly: true,
      }),
    );
    const afterAttempt = updateTabContent(binaryTab, "mutated");
    expect(afterAttempt.dirty).toBe(false);
    expect(afterAttempt.content).toBe("");
  });

  it("detects 409 / editor_file_conflict errors and resolves conflict via reload or force overwrite", () => {
    expect(isEditorConflictError({ status: 409 })).toBe(true);
    expect(isEditorConflictError({ code: "editor_file_conflict" })).toBe(true);
    expect(isEditorConflictError(Object.assign(new Error("conflict"), { code: "CONFLICT" }))).toBe(
      true,
    );
    expect(isEditorConflictError({ status: 500, code: "INTERNAL_ERROR" })).toBe(false);

    const dirtyTab = updateTabContent(createTabFromFile(makeSampleFile()), "local draft\n");
    const conflicted = applyConflictDetected(dirtyTab, "磁盘文件已被外部进程修改");
    expect(conflicted.conflict?.message).toBe("磁盘文件已被外部进程修改");
    expect(conflicted.dirty).toBe(true);

    // Resolution A: reload latest disk version
    const reloaded = applyDiskReload(
      { ...conflicted, viewMode: "diff", diffSource: "conflict" },
      makeSampleFile({ content: "disk latest\n", etag: "etag-v2", sizeBytes: 12 }),
    );
    expect(reloaded.conflict).toBeNull();
    expect(reloaded.dirty).toBe(false);
    expect(reloaded.etag).toBe("etag-v2");
    expect(reloaded.content).toBe("disk latest\n");
    expect(reloaded.viewMode).toBe("code");

    // Resolution B: force overwrite save
    const overwritten = applyWriteSuccess(conflicted, "local draft\n", "lf", {
      relativePath: "src/app.ts",
      etag: "etag-v3",
      sizeBytes: 12,
      updatedAt: "2026-12-20T01:00:00Z",
    });
    expect(overwritten.conflict).toBeNull();
    expect(overwritten.dirty).toBe(false);
    expect(overwritten.etag).toBe("etag-v3");
  });

  it("remaps open tabs on file or parent directory rename and disambiguates duplicate tab names", () => {
    const t1 = createTabFromFile(
      makeSampleFile({ relativePath: "src/a/index.ts", name: "index.ts" }),
    );
    const t2 = createTabFromFile(
      makeSampleFile({ relativePath: "src/b/index.ts", name: "index.ts" }),
    );
    const t3 = createTabFromFile(makeSampleFile({ relativePath: "README.md", name: "README.md" }));

    const labels = buildTabDisambiguatedLabels([t1, t2, t3]);
    expect(labels[t1.key]).toBe("src/a");
    expect(labels[t2.key]).toBe("src/b");
    expect(labels[t3.key]).toBe("");

    const remapped = remapTabsAfterRename([t1, t2, t3], "/srv/workspace/demo", "src/a", "src/core");
    expect(remapped[0]?.relativePath).toBe("src/core/index.ts");
    expect(remapped[0]?.key).toBe(makeTabKey("/srv/workspace/demo", "src/core/index.ts"));
    expect(remapped[1]?.relativePath).toBe("src/b/index.ts");
  });

  it("selects adjacent active tab cleanly when closing the current active tab", () => {
    const t1 = createTabFromFile(makeSampleFile({ relativePath: "a.ts", name: "a.ts" }));
    const t2 = createTabFromFile(makeSampleFile({ relativePath: "b.ts", name: "b.ts" }));
    const t3 = createTabFromFile(makeSampleFile({ relativePath: "c.ts", name: "c.ts" }));

    expect(selectNextActiveTabKey([t1, t2, t3], t2.key, t2.key)).toBe(t3.key);
    expect(selectNextActiveTabKey([t1, t2, t3], t3.key, t3.key)).toBe(t2.key);
    expect(selectNextActiveTabKey([t1], t1.key, t1.key)).toBeNull();
  });
});
