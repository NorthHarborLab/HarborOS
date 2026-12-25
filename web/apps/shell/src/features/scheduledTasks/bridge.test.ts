import { expect, it } from "vitest";
import { check, http, manifest, options, reply } from "../identityAdministration/kernelTest";
import { canUseScheduledTaskManagement, createScheduledTaskManagementBridge } from "./bridge";
const path = "/api/system/tasks";
const data = {
  name: "Cleanup",
  cronExpression: "0 0 * * *",
  targetEndpoint: "system://sessions.cleanup",
  payloadJson: null,
  enabled: true,
};
const job = {
  ...data,
  id: "123",
  ownerAppId: "system",
  nextRunMs: 1000,
  lastStatus: "success",
  updatedAtMs: 10,
};
const run = {
  id: "42",
  jobId: job.id,
  triggerKind: "manual",
  status: "success",
  outputSummary: "ok",
  startedAtMs: 1000,
  durationMs: 123,
};
const page = { page: 1, pageSize: 10 };
it("checks the scheduler app gate for runs", () => {
  const app = manifest({ scheduledTaskManagement: true });
  expect(canUseScheduledTaskManagement(app, app, ["read"], "task.schedule/run")).toBe(true);
  expect(canUseScheduledTaskManagement(app, undefined, ["read"], "task.schedule/run")).toBe(false);
});
it("projects cron tasks and finds details in the list", async () => {
  const bridge = createScheduledTaskManagementBridge(options());
  reply({ items: [job] }, { items: [job] });
  const result = await bridge.list({ ...page, query: "clean" });
  expect(result).toMatchObject({
    total: 1,
    items: [
      { id: "123", lastStatus: "succeeded", revision: "10", nextRunAt: "1970-01-01T00:00:01.000Z" },
    ],
  });
  expect(await bridge.get("123")).toEqual(result.items[0]);
  check(0, "GET", path);
  check(1, "GET", path);
});
it("uses exact JobInput fields, merges a partial update and handles 204 delete", async () => {
  const bridge = createScheduledTaskManagementBridge(options());
  reply(job, { items: [job] }, job, undefined);
  expect(
    await bridge.create({
      name: "Cleanup",
      scheduleKind: "cron",
      cronExpression: data.cronExpression,
      executorKey: data.targetEndpoint,
      parametersJson: "",
      enabled: true,
    }),
  ).toEqual({ id: "123", revision: "10" });
  check(0, "POST", path, data);
  await bridge.update("123", { revision: "10", enabled: false, parametersJson: "{}" });
  check(2, "PUT", path + "/123", { ...data, enabled: false, payloadJson: "{}" });
  expect(await bridge.remove("123", "10")).toEqual({ deleted: true, id: "123" });
  check(3, "DELETE", path + "/123");
});
it("uses bodyless run and maps the synchronous result and history", async () => {
  const bridge = createScheduledTaskManagementBridge(options());
  reply(run, { items: [run, { ...run, status: "failed", outputSummary: "failed" }] });
  expect(await bridge.run("123", "10")).toMatchObject({ executionId: "42", taskId: "123", run });
  expect(await bridge.history("123", { ...page, status: "failed" })).toMatchObject({
    total: 1,
    items: [{ source: "manual", errorMessage: "failed", completedAt: "1970-01-01T00:00:01.123Z" }],
  });
  check(0, "POST", path + "/123/run");
  check(1, "GET", path + "/123/runs");
});
it("rejects unsupported schedules before sending a write", async () => {
  await expect(
    createScheduledTaskManagementBridge(options()).create({ scheduleKind: "once" }),
  ).rejects.toMatchObject({ code: "UNSUPPORTED" });
  expect(http).not.toHaveBeenCalled();
});
it("surfaces a failed synchronous execution even when the HTTP request succeeds", async () => {
  reply({ ...run, status: "failed", outputSummary: "timeout" });
  await expect(createScheduledTaskManagementBridge(options()).run("123")).rejects.toMatchObject({
    code: "task_failed",
    run: { id: "42", status: "failed" },
  });
});
