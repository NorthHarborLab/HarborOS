import { expect, it } from "vitest";
import { policySnapshot } from "./policy";
const items = (["critical", "info", "warning"] as const).map((level) => ({
  level,
  inboxEnabled: true,
  telegramEnabled: level !== "info",
  emailEnabled: level === "critical",
}));
it("keeps a separate ordered reset snapshot with all nine switches", () => {
  const snapshot = policySnapshot(items);
  const draft = policySnapshot(snapshot);
  draft[0]!.emailEnabled = true;
  expect(snapshot.map((item) => item.level)).toEqual(["info", "warning", "critical"]);
  expect(policySnapshot(snapshot)[0]?.emailEnabled).toBe(false);
  expect(draft[2]).toEqual(items[0]);
});
it("never saves defaults over missing or duplicated server levels", () => {
  expect(() => policySnapshot([])).toThrow();
  expect(() => policySnapshot([items[0]!, items[0]!, items[2]!])).toThrow();
});
