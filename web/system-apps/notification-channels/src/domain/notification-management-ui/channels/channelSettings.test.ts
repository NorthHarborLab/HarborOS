import { expect, it } from "vitest";
import type { DesktopNotificationChannelEditableField } from "@mistyberry/desktop-sdk";
import { channelDraft, channelUpdate, testTarget } from "./channelSettings";
import { vaultRecordReference } from "./senderSecretReference";
const row = {
  id: "email",
  name: "邮件",
  settingsJson: "{}",
  version: "9223372036854775807",
  isEnabled: false,
  secretReference: null,
};
const editableFields: DesktopNotificationChannelEditableField[] = [
  "name",
  "settings",
  "isEnabled",
  "secretReference",
];
const access = { id: row.id, editableFields };
it("requires visible fields, current access and exact channel identity", () => {
  expect(() => channelDraft({ ...row, version: undefined }, access)).toThrow();
  expect(() => channelDraft(row, { ...access, id: "telegram" })).toThrow();
  expect(() => channelDraft(row, { id: "email", editableFields: ["settings"] })).toThrow();
});
it("submits structured SMTP settings and requires a credential for authentication", () => {
  const draft = channelDraft(row, access);
  draft.isEnabled = true;
  expect(() => channelUpdate("email", draft)).toThrow();
  Object.assign(draft, { host: " smtp.test ", fromAddress: "me@example.org", username: "user" });
  expect(() => channelUpdate("email", draft)).toThrow();
  draft.secretReference = vaultRecordReference("secrets/mail");
  const value = channelUpdate("email", draft);
  expect(value.version).toBe(row.version);
  expect(JSON.parse(value.settingsJson)).toEqual({
    host: "smtp.test",
    fromAddress: "me@example.org",
    port: 587,
    enableSsl: true,
    username: "user",
  });
  expect(() => channelUpdate("email", { ...draft, port: 65536 })).toThrow();
});
it("isolates Bot timeout and validates test targets", () => {
  const draft = channelDraft({ ...row, id: "telegram" }, { ...access, id: "telegram" });
  draft.isEnabled = true;
  expect(() => channelUpdate("telegram", draft)).toThrow();
  draft.secretReference = vaultRecordReference("secrets/bot");
  expect(JSON.parse(channelUpdate("telegram", draft).settingsJson)).toEqual({ timeoutSeconds: 10 });
  expect(() => channelUpdate("telegram", { ...draft, timeoutSeconds: 1 })).toThrow();
  expect(testTarget("email", "invalid")).toBeTruthy();
  expect(testTarget("telegram", "x".repeat(65))).toBeTruthy();
  expect(testTarget("telegram", "-12345")).toBe("");
});
