import { expect, it } from "vitest";
import { formFromData, serializeSecretForm } from "./secretForm";

it("round trips nested values, empty strings, arrays and special property names", () => {
  const source = Object.fromEntries([
    [" spaced key ", ""],
    ["a.b", { items: [null, true, 2] }],
    ['quote"key', "safe"],
    ["markup", '<script>alert("x")</script>\nnext'],
  ]);
  expect(serializeSecretForm(formFromData(source)).data).toEqual(source);
});
it("clearly rejects prototype property names forbidden by the lossless parser", () => {
  for (const key of ["__proto__", "constructor"]) {
    const root = formFromData({ safe: "value" });
    root.entries[0]!.key = key;
    expect(() => serializeSecretForm(root)).toThrow("不支持字段名");
  }
});
it("rejects duplicate object fields without overwriting", () => {
  const root = formFromData({ first: "one" });
  root.entries.push({ ...root.entries[0]!, id: "duplicate" });
  expect(() => serializeSecretForm(root)).toThrow("重复字段");
});
it("validates number text before native conversion and rejects unsafe precision", () => {
  const root = formFromData({ value: 1 });
  const number = root.entries[0]!.value;
  number.text = "01";
  expect(() => serializeSecretForm(root)).toThrow("有效的 JSON 数字");
  number.text = "9007199254740993";
  expect(() => serializeSecretForm(root)).toThrow("无法精确保留");
  number.text = "1e999";
  expect(() => serializeSecretForm(root)).toThrow("数字范围");
  number.text = "1e-999";
  expect(() => serializeSecretForm(root)).toThrow("太接近零");
  number.text = "1.234567890123456789";
  expect(() => serializeSecretForm(root)).toThrow("无法精确保留");
  for (const [text, expected] of [
    ["1e3", 1000],
    ["1e-3", 0.001],
  ] as const) {
    number.text = text;
    expect(serializeSecretForm(root).data).toEqual({ value: expected });
  }
});
