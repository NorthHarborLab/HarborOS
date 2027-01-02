import * as tm from "vscode-textmate";
import * as onig from "vscode-oniguruma";
import wasm from "vscode-oniguruma/release/onig.wasm?url";
import type { Grammar } from "./types";
import { category } from "./tokens";

const onigLib = fetch(wasm).then(async (response) => {
  await onig.loadWASM(await response.arrayBuffer());
  return onig;
});
let registry: tm.Registry;
self.onmessage = async ({
  data,
}: MessageEvent<{ grammars: Grammar[]; scope: string; text: string; id: number }>) => {
  try {
    if (data.grammars) {
      const known = new Map(data.grammars.map((g) => [g.scope, g]));
      registry = new tm.Registry({
        onigLib,
        loadGrammar: async (scope) => {
          const g = known.get(scope);
          return g ? tm.parseRawGrammar(g.source, g.path) : null;
        },
      });
    }
    const grammar = await registry.loadGrammar(data.scope);
    if (!grammar) throw Error();
    let state = tm.INITIAL,
      previous = 0,
      column = 0;
    const tokens: number[] = [];
    const lines = data.text.split(/\r?\n/);
    for (const [i, line] of lines.entries()) {
      if (line.length > 16000) continue;
      const result = grammar.tokenizeLine(line, state, 40);
      state = result.ruleStack;
      for (const token of result.tokens) {
        const length = Math.min(line.length, token.endIndex) - token.startIndex;
        const type = category(token.scopes);
        if (length <= 0 || type === 8) continue;
        tokens.push(
          i - previous,
          token.startIndex - (previous === i ? column : 0),
          length,
          type,
          0,
        );
        column = token.startIndex;
        previous = i;
      }
    }
    const packed = new Uint32Array(tokens);
    self.postMessage({ id: data.id, packed }, { transfer: [packed.buffer] });
  } catch {
    self.postMessage({ id: data.id, error: true });
  }
};
