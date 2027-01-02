import { expect, it } from "vitest";
import type { ScheduledTaskRecord } from "@mistyberry/desktop-sdk";
import { emptyDraft, permittedDraft, validDraft } from "./fields";
import { ownerAppLabel, schedule, sourceLabel } from "./format";
import { inputFields } from "./permissions";

function makeTask(overrides: Partial<ScheduledTaskRecord> = {}): ScheduledTaskRecord {
  return {
    id: "1001",
    name: "示例任务",
    targetService: "mistyberry-host",
    executorKey: "noop",
    scheduleKind: "interval",
    intervalSeconds: 60,
    timeZoneId: "Asia/Shanghai",
    enabled: true,
    timeoutSeconds: 30,
    maxAttempts: 3,
    retryDelaySeconds: 10,
    parametersJson: "{}",
    revision: "1",
    ...overrides,
  };
}

it("requires a module executor and validates JSON object parameters", () => {
  const draft = {
    ...emptyDraft(),
    name: "定时任务",
    targetService: "reporting",
    executorKey: "refresh",
  };
  expect(validDraft(draft, [...inputFields], true)).toBe(true);
  expect(validDraft({ ...draft, parametersJson: "[]" }, [...inputFields], true)).toBe(false);
  expect(validDraft({ ...draft, executorKey: "" }, [...inputFields], true)).toBe(false);
});

it("accepts a configured executor and validates once trigger timestamps", () => {
  const configured = {
    ...emptyDraft(),
    name: "Webhook 单次通知",
    configuredExecutorId: "9007199254740993",
    scheduleKind: "once" as const,
    runAt: "2027-01-01T12:00:00Z",
    intervalSeconds: undefined,
  };
  expect(validDraft(configured, [...inputFields], true)).toBe(true);
  expect(validDraft({ ...configured, runAt: "not-a-date" }, [...inputFields], true)).toBe(false);
  expect(validDraft({ ...configured, runAt: null }, [...inputFields], true)).toBe(false);
  expect(validDraft({ ...configured, configuredExecutorId: null }, [...inputFields], true)).toBe(
    false,
  );
});

it("submits only permitted edit fields and preserves the optimistic revision", () => {
  expect(
    permittedDraft({ ...emptyDraft(), revision: "7", intervalSeconds: 30 }, ["intervalSeconds"]),
  ).toEqual({ revision: "7", intervalSeconds: 30 });
});

it("formats source, owning app labels, and once schedule descriptions", () => {
  expect(sourceLabel(makeTask({ managementMode: "user" }))).toBe("手动任务");
  expect(sourceLabel(makeTask({ managementMode: "app", ownerAppId: "host-gateway" }))).toBe(
    "应用托管",
  );
  expect(sourceLabel(makeTask({ managementMode: "app", ownerAppId: "builtin-memos" }))).toBe(
    "备忘提醒",
  );
  expect(ownerAppLabel(makeTask({ ownerAppId: "host-gateway" }))).toBe("MistyBerry Gateway");
  expect(ownerAppLabel(makeTask({ ownerAppId: "builtin-memos" }))).toBe("桌面备忘录");
  expect(ownerAppLabel(makeTask({ ownerService: "mistyberry-custom" }))).toBe("mistyberry-custom");
  expect(ownerAppLabel(makeTask())).toBe("手动任务");
  expect(schedule(makeTask({ scheduleKind: "once", runAt: "2027-01-01T00:00:00Z" }))).toContain(
    "单次 · ",
  );
});

it.each(["permission-catalog", "permission-management"])(
  "labels managed identity tasks from %s",
  (ownerAppId) => {
    expect(ownerAppLabel(makeTask({ ownerAppId }))).toBe("角色权限");
  },
);
