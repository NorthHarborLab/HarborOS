import { expect, it } from "vitest";
import { appendEditorQuote } from "./helpers/editorQuote";
const selection = {
  path: "src/demo.md",
  start: 2,
  end: 4,
  dirty: true,
  text: "one\n\x60\x60\x60\ntwo",
};
it("quotes a modified selection without closing the surrounding block", () => {
  const result = appendEditorQuote("草稿", selection);
  expect(result).toBe(
    '草稿\n\n"src/demo.md" L2–4 （未保存）\n\x60\x60\x60\x60\none\n\x60\x60\x60\ntwo\n\x60\x60\x60\x60\n',
  );
});
it("keeps the draft intact when it cannot fit", () => {
  expect(appendEditorQuote("x".repeat(64000), selection)).toBeNull();
  expect(appendEditorQuote("", { ...selection, dirty: false })).not.toContain("未保存");
});
