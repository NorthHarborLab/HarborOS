import { describe, expect, it } from "vitest";
import {
  parseBatch,
  parseOpenParams,
  revision,
  optionalInteger,
  describe as resultText,
} from "./values";

describe("实验室输入边界", () => {
  it("保留允许的打开参数类型", () => {
    expect(parseOpenParams('{"text":"中文","count":2,"enabled":true,"empty":null}')).toEqual({
      text: "中文",
      count: 2,
      enabled: true,
      empty: null,
    });
  });
  it.each(["[]", "null", '{"nested":{}}', '{"list":[]}'])("拒绝非法打开参数 %s", (value) => {
    expect(() => parseOpenParams(value)).toThrow();
  });
  it("区分不校验、仅新增和指定版本", () => {
    expect(revision("")).toBeUndefined();
    expect(revision("null")).toBeNull();
    expect(revision("2")).toBe(2);
  });
  it.each(["-1", "1.5", "NaN", "Infinity", "9007199254740992"])("拒绝无效版本 %s", (value) => {
    expect(() => optionalInteger(value, "版本")).toThrow();
  });
  it("保留批量写入的并发与过期约束", () => {
    expect(
      parseBatch(
        '[{"type":"set","key":"lab:a","value":null,"expectedRevision":null,"ttlMs":1000},{"type":"remove","key":"lab:b","expectedRevision":3}]',
      ),
    ).toEqual([
      { type: "set", key: "lab:a", value: null, expectedRevision: null, ttlMs: 1000 },
      { type: "remove", key: "lab:b", expectedRevision: 3 },
    ]);
  });
  it.each([
    "{}",
    "[]",
    "[null]",
    '[{"type":"set","key":"a"}]',
    '[{"type":"clear","key":"a"}]',
    '[{"type":"set","key":"a","value":1,"ttlMs":-1}]',
    '[{"type":"remove","key":"a","expectedRevision":"1"}]',
  ])("拒绝有歧义的批量输入 %s", (value) => {
    expect(() => parseBatch(value)).toThrow();
  });
  it("错误结果保留 SDK 错误码", () => {
    expect(resultText(Object.assign(new Error("版本冲突"), { code: "CONFLICT" }))).toBe(
      "CONFLICT: 版本冲突",
    );
    expect(resultText(false)).toBe("false");
    expect(resultText(undefined)).toBe("操作完成");
  });
});
