import { describe, it, expect } from "vitest";
import { cursorWindow } from "../helpers/nextEdit";
function snapshot(lines: string[], line: number, saved = "", dirty = false) {
  return cursorWindow(
    {
      getLineCount: () => lines.length,
      getLineLength: (i) => lines[i - 1]!.length,
      getLineContent: (i) => lines[i - 1]!,
      getEOL: () => "\r\n",
    },
    { lineNumber: line, column: 1 },
    saved,
    dirty,
  );
}
describe("下一处编辑的发送范围", () => {
  it("最多向上和向下各取 30 行，不含删除前的内容", () => {
    const rows = Array.from({ length: 100 }, (_, i) => String(i));
    const result = snapshot(rows, 41, rows.join("\r\n").replace("40", "old-secret"), true);
    expect(result?.range).toEqual({
      startLineNumber: 11,
      endLineNumber: 71,
      startColumn: 1,
      endColumn: 3,
    });
    expect(result?.cursor.changedLines).toEqual([41]);
    expect(JSON.stringify(result)).not.toContain("old-secret");
  });
  it("先核算 CRLF 和代理对，不跨过超长相邻行取更远文本", () => {
    const line = "🎈".repeat(4095);
    expect(snapshot(["old", "big", line, ""], 3)?.range).toEqual({
      startLineNumber: 3,
      endLineNumber: 4,
      startColumn: 1,
      endColumn: 1,
    });
    expect(snapshot([line + "123"], 1)).toBeNull();
  });
  it("空文件仍允许在光标插入", () => {
    expect(snapshot([""], 1)?.range.endColumn).toBe(1);
  });
});
