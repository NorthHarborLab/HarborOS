import { expect, test } from "@playwright/test";
import { enumDictionaryFixture } from "./helpers/enumDictionarySeed";

test("browser enum fixtures follow deployment labels and reject unknown dictionaries", () => {
  for (const [key, value, label, color] of [
    ["enum.audit-export-status", "published", "已发布", "success"],
    ["enum.security-phase", "pre-auth", "认证前", "info"],
    ["enum.customer-business-value", "released", "已发放", "success"],
    ["enum.storage-entry-status", "ready", "已就绪", "success"],
    ["enum.default-state", "false", "非默认", "neutral"],
    ["enum.configuration-value-type", "decimal", "小数", "info"],
  ]) {
    expect(enumDictionaryFixture(key!)?.items).toContainEqual({ value, label, color });
  }
  expect(enumDictionaryFixture("enum.unknown-test-dictionary")).toBeUndefined();
});
