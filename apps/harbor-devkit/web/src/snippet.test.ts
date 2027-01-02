import { describe, expect, it } from "vitest";
import {
  canSaveSnippet,
  filterSnippets,
  parseImportedFileDraft,
  type SnippetItem,
} from "./snippet";

describe("snippet helpers", () => {
  it("rejects blank or oversized snippets before writing", () => {
    expect(canSaveSnippet(" ", "code")).toBe(false);
    expect(canSaveSnippet("draft", "\t")).toBe(false);
    expect(canSaveSnippet("a".repeat(121), "const x = 1")).toBe(false);
    expect(canSaveSnippet("草稿", "const value = 1")).toBe(true);
  });

  it("filters snippets by title, kind or content keyword", () => {
    const sample: SnippetItem[] = [
      {
        id: "1",
        title: "Health probe",
        kind: "api",
        content: "GET /status",
        createdAt: "2026-12-29T00:00:00Z",
      },
      {
        id: "2",
        title: "SQLite transaction",
        kind: "code",
        content: "BEGIN IMMEDIATE;",
        createdAt: "2026-12-29T00:01:00Z",
      },
    ];
    expect(filterSnippets(sample, "  ")).toHaveLength(2);
    expect(filterSnippets(sample, "sqlite")).toEqual([sample[1]]);
    expect(filterSnippets(sample, "GET /status")).toEqual([sample[0]]);
  });

  it("parses open-in-devkit file handler launch params", () => {
    expect(parseImportedFileDraft(undefined)).toBeNull();
    expect(parseImportedFileDraft({ intent: "other", filePath: "/a/b.ts" })).toBeNull();
    expect(
      parseImportedFileDraft({ intent: "open-in-devkit", filePath: "/home/demo/check.ts" }),
    ).toEqual({
      filePath: "/home/demo/check.ts",
      title: "check.ts",
      content: "// Imported from MistyBerry File: /home/demo/check.ts\n",
    });
  });
});
