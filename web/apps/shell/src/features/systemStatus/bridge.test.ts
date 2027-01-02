import { expect, it } from "vitest";
import { check, http, options, reply } from "../identityAdministration/kernelTest";
import { createSystemStatusBridge, parseSystemStatus } from "./bridge";

const probes = {
  coreDb: true,
  secretsDb: true,
  opsDb: true,
  aiDb: true,
  auditStore: true,
  hostAgent: true,
  packageSupervisor: true,
  cronScheduler: true,
};
it("projects all eight probes, ignoring host metadata", () => {
  expect(parseSystemStatus({ ...probes, uptimeSeconds: 7, architecture: "X64" })).toEqual({
    project: "MistyBerry",
    ready: true,
    services: Object.keys(probes).map((appId) => ({ appId, ready: true })),
  });
});
it("coalesces pending requests and treats a false probe in HTTP 200 as degraded", async () => {
  reply({ ...probes, hostAgent: false }, probes);
  const bridge = createSystemStatusBridge(options());
  const first = bridge.get();
  expect(bridge.get()).toBe(first);
  expect((await first).ready).toBe(false);
  expect((await bridge.get()).ready).toBe(true);
  expect(http).toHaveBeenCalledTimes(2);
  check(0, "GET", "/api/system/status");
});
it("rejects missing or nonboolean probes", () => {
  expect(() => parseSystemStatus({ ...probes, coreDb: undefined })).toThrow();
  expect(() => parseSystemStatus({ ...probes, secretsDb: "false" })).toThrow();
});
it("discards status after the window closes", async () => {
  const opts = options();
  reply(probes);
  const pending = createSystemStatusBridge(opts).get();
  opts.controller.abort();
  await expect(pending).rejects.toMatchObject({ status: 403 });
});
