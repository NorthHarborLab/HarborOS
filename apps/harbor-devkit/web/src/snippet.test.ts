import { expect, it } from "vitest";
import { canSaveSnippet } from "./snippet";

it("rejects blank snippets before writing", () => {
  expect(canSaveSnippet(" ", "code")).toBe(false);
  expect(canSaveSnippet("draft", "\t")).toBe(false);
  expect(canSaveSnippet("草稿", "const value = 1")).toBe(true);
});
