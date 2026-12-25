import { expect, it } from "vitest";
import { parseSecretKeyReferences, parseSecretRecordReferences } from "./secretKeyReferences";

function decode(reference: string): { path: string; key: string } {
  const encoded = reference.slice("vault:kv:".length).replaceAll("-", "+").replaceAll("_", "/");
  const bytes = Uint8Array.from(atob(encoded), (char) => char.charCodeAt(0));
  return JSON.parse(new TextDecoder().decode(bytes)) as { path: string; key: string };
}

it("preserves exact record paths and Unicode keys while removing duplicate pairs", () => {
  const keys = ["mail", " 密钥/#% ", "mail", "x".repeat(256), "\uFEFFkey"];
  const references = parseSecretKeyReferences([
    { path: "secrets/providers/sendgrid", keys },
    { path: "secrets/providers/sendgrid", keys: ["mail"] },
    { path: "secrets/providers/mailgun", keys: ["mail"] },
  ]);
  const decoded = references.map((reference) => {
    expect(reference).toMatch(/^vault:kv:[A-Za-z0-9_-]+$/);
    expect(reference.length).toBeLessThanOrEqual(4096);
    return decode(reference);
  });
  expect(decoded).toEqual([
    { path: "secrets/providers/sendgrid", key: keys[0] },
    { path: "secrets/providers/sendgrid", key: keys[1] },
    { path: "secrets/providers/sendgrid", key: keys[3] },
    { path: "secrets/providers/sendgrid", key: keys[4] },
    { path: "secrets/providers/mailgun", key: "mail" },
  ]);
  expect(parseSecretKeyReferences([])).toEqual([]);
});

it("supports complete deep directories and records with more than one hundred keys", () => {
  const keys = Array.from({ length: 137 }, (_, index) => `key-${index}`);
  const references = parseSecretKeyReferences([
    { path: "secrets/region.eu/providers/sendgrid/production", keys },
  ]);
  expect(references).toHaveLength(137);
  expect(decode(references[136]!)).toEqual({
    path: "secrets/region.eu/providers/sendgrid/production",
    key: "key-136",
  });
});

it("returns whole-record references for every path without a field-selection limit", () => {
  const paths = [
    "mail/sendgrid",
    "通知/密钥",
    ...Array.from({ length: 137 }, (_, index) => `secrets/region.eu/record-${index}`),
  ];
  const references = parseSecretRecordReferences([...paths, paths[0]]);
  expect(references).toHaveLength(paths.length);
  expect(
    references.map((reference) => {
      expect(reference).toMatch(/^vault:record:[A-Za-z0-9_-]+$/);
      return new TextDecoder().decode(
        Uint8Array.from(
          atob(reference.slice("vault:record:".length).replaceAll("-", "+").replaceAll("_", "/")),
          (char) => char.charCodeAt(0),
        ),
      );
    }),
  ).toEqual(paths);
  expect(parseSecretRecordReferences([])).toEqual([]);
});

it.each<unknown>([
  {},
  [null],
  [1],
  [{ path: "secrets/mail", data: { password: "must-not-cross" } }],
  ["/other/mail"],
  ["secrets/../mail"],
  ["secrets/mail/"],
  ["secrets/mail\n"],
  Array.from({ length: 100001 }, () => "secrets/mail"),
])("rejects invalid whole-record metadata", (value) => {
  expect(() => parseSecretRecordReferences(value)).toThrow("密钥目录响应格式错误");
});

it.each<unknown>([
  {},
  [null],
  [1],
  [{ path: "secrets/sendgrid", keys: ["mail"], value: "must-not-pass" }],
  [{ path: "secrets/sendgrid", keys: ["mail"], data: {} }],
  [{ path: "secrets/sendgrid" }],
  [{ keys: ["mail"] }],
  [{ path: "secrets/sendgrid", keys: "mail" }],
  [{ path: "secrets/sendgrid", keys: [""] }],
  [{ path: "secrets/sendgrid", keys: ["x".repeat(257)] }],
  [{ path: "secrets/sendgrid", keys: ["\uD800"] }],
])("rejects malformed metadata instead of coercing values: %j", (value) => {
  expect(() => parseSecretKeyReferences(value)).toThrow("密钥目录响应格式错误");
});

it.each([
  "",
  "secrets/",
  "/secrets/sendgrid",
  " secrets/sendgrid",
  "secrets/sendgrid ",
  "secrets/sendgrid\n",
  "secrets/sendgrid\r\n",
  "secrets/sendgrid\u2028",
  "secrets//sendgrid",
  "secrets/./sendgrid",
  "secrets/../sendgrid",
  "secrets/%2e%2e/sendgrid",
  "secrets%2fsendgrid",
  "secrets\\sendgrid",
  ".hidden/sendgrid",
  `secrets/${"x".repeat(505)}`,
])("rejects non-canonical or out-of-scope secret paths: %s", (path) => {
  expect(() => parseSecretKeyReferences([{ path, keys: ["mail"] }])).toThrow(
    "密钥目录响应格式错误",
  );
});
