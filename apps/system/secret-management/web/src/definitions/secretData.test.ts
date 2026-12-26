import { expect, it } from "vitest";
import { parseSecretData } from "./secretData";

it("preserves every supported JSON value type", () => {
  expect(
    parseSecretData('{"text":"x","number":2,"bool":true,"nil":null,"nested":{"items":[1,false]}}'),
  ).toEqual({ text: "x", number: 2, bool: true, nil: null, nested: { items: [1, false] } });
});

it("requires an object root", () => {
  for (const value of ["null", "[]", '"secret"', "invalid"])
    expect(() => parseSecretData(value)).toThrow();
});

it("rejects integers that JavaScript cannot preserve exactly", () => {
  expect(() => parseSecretData('{"unsafe":9007199254740993}')).toThrow("无法精确保留");
  expect(parseSecretData('{"safe":9007199254740991}')).toEqual({ safe: 9007199254740991 });
});
