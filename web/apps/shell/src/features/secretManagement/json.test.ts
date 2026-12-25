import { expect, it } from "vitest";
import { parseSecretPage, parseSecretReveal } from "./json";
import { parseSecretResponseJson } from "./bridge";

it("accepts metadata pages without secret values and rejects additional fields", () => {
  expect(
    parseSecretPage({
      items: [
        {
          path: "folder",
          name: "folder",
          isDirectory: true,
          version: null,
          updatedAt: null,
          deleted: null,
        },
        { path: "notification", name: "notification", isDirectory: false, version: 2 },
      ],
      total: 2,
      offset: 0,
      limit: 50,
    }).items[1],
  ).toMatchObject({ path: "notification", version: 2 });
  expect(() =>
    parseSecretPage({
      items: [
        {
          path: "notification",
          name: "notification",
          isDirectory: false,
          data: { password: "leak" },
        },
      ],
      total: 1,
      offset: 0,
      limit: 50,
    }),
  ).toThrow();
});

it("rejects unsafe integers before native JSON parsing can round them", () => {
  expect(() =>
    parseSecretResponseJson(
      '{"path":"notification","version":3,"data":{"unsafe":9007199254740993}}',
    ),
  ).toThrow("无法精确保留");
});

it("keeps all JSON value types in an explicitly revealed response", () => {
  const data = { text: "value", number: 3, bool: false, nil: null, nested: { array: [1, true] } };
  expect(parseSecretReveal({ path: "notification", version: 3, data })).toEqual({
    path: "notification",
    version: 3,
    data,
  });
  expect(() =>
    parseSecretReveal({ path: "notification", version: 3, data, unknown: true }),
  ).toThrow();
});
