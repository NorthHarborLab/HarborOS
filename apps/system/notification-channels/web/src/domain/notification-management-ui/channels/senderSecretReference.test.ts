import { describe, expect, it } from "vitest";
import {
  vaultRecordReference,
  vaultSecretReference,
  parseVaultRecordReference,
  senderSecretReferenceView,
} from "./senderSecretReference";

describe("senderSecretReference", () => {
  it.each(["secrets/sendgrid", "secrets/providers/mail-api.v2", "mail/sendgrid", "通知/邮件"])(
    "严格往返整条记录路径 %s",
    (path) => {
      const reference = vaultRecordReference(path);
      expect(reference).toMatch(/^vault:record:[A-Za-z0-9_-]+$/u);
      expect(parseVaultRecordReference(reference)).toBe(path);
      expect(senderSecretReferenceView(reference)).toEqual({ kind: "record", path, label: path });
    },
  );

  it.each([
    "secrets/sendgrid\n",
    " secrets/sendgrid",
    "secrets//sendgrid",
    "secrets/../sendgrid",
    "/secret/sendgrid",
    ".sendgrid",
  ])("拒绝非规范整记录路径 %j", (path) =>
    expect(() => vaultRecordReference(path)).toThrow("密钥记录路径无效"),
  );

  it("拒绝非 canonical、损坏和越界的整记录引用", () => {
    expect(parseVaultRecordReference("vault:record:c2VjcmV0cy9tYWls=")).toBeUndefined();
    expect(senderSecretReferenceView("vault:record:not+base64")).toEqual({
      kind: "invalid",
      label: "无效密钥记录引用",
    });
    expect(() => vaultRecordReference(`secrets/${"a".repeat(505)}`)).toThrow();
  });

  it.each(["api key/%", "  keep spaces  ", "通知/令牌", "\uFEFFleading-bom"])(
    "往返保留记录字段 %s",
    (key) => {
      const binding = { path: "secrets/sendgrid", key };
      const reference = vaultSecretReference(binding);
      expect(reference).toMatch(/^vault:kv:/u);
      expect(senderSecretReferenceView(reference)).toEqual({
        kind: "kv",
        binding,
        label: `secrets/sendgrid · ${key}`,
      });
    },
  );

  it("限制字段字符数并拒绝无效 UTF-16", () => {
    expect(() => vaultSecretReference({ path: "secrets/a", key: "中".repeat(256) })).not.toThrow();
    expect(() => vaultSecretReference({ path: "secrets/a", key: "中".repeat(257) })).toThrow();
    expect(() => vaultSecretReference({ path: "secrets/a", key: "\ud800" })).toThrow();
  });

  it.each([
    "secrets/sendgrid\n",
    "secrets/sendgrid\r\n",
    "secrets//sendgrid",
    "secrets/../sendgrid",
  ])("拒绝非规范记录路径 %j", (path) =>
    expect(() => vaultSecretReference({ path, key: "apiKey" })).toThrow(),
  );

  it("拒绝旧引用和损坏的新引用", () => {
    expect(senderSecretReferenceView("Notification__SenderSecrets__mail")).toEqual({
      kind: "invalid",
      label: "无效密钥引用",
    });
    expect(senderSecretReferenceView("vault:secret:eA")).toEqual({
      kind: "invalid",
      label: "无效密钥引用",
    });
    expect(senderSecretReferenceView("vault:kv:not+base64")).toEqual({
      kind: "invalid",
      label: "无效密钥引用",
    });
  });
});
