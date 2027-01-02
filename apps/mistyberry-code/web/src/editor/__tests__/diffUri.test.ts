import { expect, it } from "vitest";
import ts from "typescript";
import { diffUri } from "../helpers/diffUri";

it.each([
  ["typescript", "nested/page.ts", ".ts"],
  ["typescript", "nested/Page.TSX", ".tsx"],
  ["javascript", "nested/util.js", ".js"],
  ["javascript", "nested/view.jsx", ".jsx"],
])(
  "keeps %s previews of %s distinct and visible to script diagnostics",
  (language, path, suffix) => {
    const names = Array.from({ length: 3 }, () => {
      const uri = diffUri(language, path)!;
      expect(uri.path.endsWith(suffix)).toBe(true);
      return uri.scheme + "://" + uri.authority + uri.path;
    });
    expect(new Set(names).size).toBe(names.length);
    const worker = ts.createLanguageService({
      getCompilationSettings: () => ({ allowJs: true, noLib: true, jsx: ts.JsxEmit.Preserve }),
      getScriptFileNames: () => names,
      getScriptVersion: () => "1",
      getScriptSnapshot: (file) =>
        names.includes(file) ? ts.ScriptSnapshot.fromString("const broken = ;") : undefined,
      getCurrentDirectory: () => "/",
      getDefaultLibFileName: () => "lib.d.ts",
      fileExists: (file) => names.includes(file),
      readFile: () => undefined,
    });
    try {
      for (const name of names)
        expect(worker.getSyntacticDiagnostics(name).length).toBeGreaterThan(0);
    } finally {
      worker.dispose();
    }
  },
);

it("leaves non-script previews on Monaco's default model addressing", () => {
  expect(diffUri("plaintext", "note.ts")).toBeUndefined();
});
