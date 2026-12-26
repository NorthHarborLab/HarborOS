import { Language, Parser } from "web-tree-sitter";
import runtime from "web-tree-sitter/web-tree-sitter.wasm?url";
import csharp from "tree-sitter-c-sharp/tree-sitter-c_sharp.wasm?url";
import python from "tree-sitter-python/tree-sitter-python.wasm?url";
import type { SyntaxLanguage, SyntaxRequest, SyntaxResponse } from "../definitions/nativeSyntax";
import { pythonImports } from "./pythonImports";
import { collectSyntax } from "./nativeSymbols";

async function load(language: SyntaxLanguage) {
  await Parser.init({ locateFile: () => runtime });
  const grammar = await Language.load(language === "csharp" ? csharp : python);
  const parser = new Parser();
  parser.setLanguage(grammar);
  return parser;
}

let ready: Promise<Parser> | undefined;
self.onmessage = async ({ data }: MessageEvent<SyntaxRequest & { importsOnly?: boolean }>) => {
  const response: SyntaxResponse = { version: data.version, result: null };
  try {
    ready ??= load(data.language);
    const parser = await ready;
    const tree = parser.parse(data.text);
    if (tree) {
      try {
        if (data.importsOnly && data.language === "python") {
          self.postMessage({ version: data.version, result: pythonImports(tree) });
          return;
        }
        response.result = collectSyntax(tree, data.language);
      } finally {
        tree.delete();
      }
    }
  } catch {
    response.result = null;
  }
  self.postMessage(response);
};
