import type { DesktopSystemStatus, DesktopSystemStatusApi } from "@desktop/contracts";
import { kernelClient } from "../identityAdministration/kernel";

const probes = [
  "coreDb",
  "secretsDb",
  "opsDb",
  "aiDb",
  "auditStore",
  "hostAgent",
  "packageSupervisor",
  "cronScheduler",
] as const;

export function parseSystemStatus(value: unknown, status = 200): DesktopSystemStatus {
  if (status !== 200 || !value || typeof value !== "object")
    throw new Error("invalid_system_status");
  const services = probes.map((appId) => {
    const ready: unknown = Reflect.get(value, appId);
    if (typeof ready !== "boolean") throw new Error("invalid_system_status");
    return { appId, ready };
  });
  return { project: "MistyBerry", ready: services.every((item) => item.ready), services };
}

export function createSystemStatusBridge(options: {
  signal: AbortSignal;
  active(): boolean;
}): DesktopSystemStatusApi {
  const { ensure, send } = kernelClient(options);
  let pending: Promise<DesktopSystemStatus> | undefined;
  return {
    get() {
      ensure();
      if (!pending) {
        const signal = AbortSignal.any([options.signal, AbortSignal.timeout(10_000)]);
        pending = send("/api/system/status", "GET", undefined, signal)
          .then(parseSystemStatus)
          .finally(() => {
            pending = undefined;
          });
      }
      return pending;
    },
  };
}
