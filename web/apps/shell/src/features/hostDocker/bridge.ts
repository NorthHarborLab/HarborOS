import type { DesktopHostDocker } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { request } from "../auth/api";
import { requestUrl, type RequestQueryValue } from "../auth/requestUrl";
import { canUseModulePermission } from "../desktop/moduleAccess";
import { parseTerminalTicket } from "../hostTerminal/json";
import {
  parseHostDockerContainerActionResult,
  parseHostDockerContainerList,
  parseHostDockerContainerLogs,
  parseHostDockerImages,
  parseHostDockerNetworks,
  parseHostDockerOverview,
  parseHostDockerPruneResult,
  parseHostDockerRemoveImageResult,
  parseHostDockerStackDetail,
  parseHostDockerStacks,
  parseHostDockerStreamJob,
  parseHostDockerVolumes,
} from "./json";

export function canUseHostDocker(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostDocker === true &&
    installed.hostDocker === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.docker/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

function queryValues(input?: object): Record<string, RequestQueryValue> | undefined {
  if (!input) return undefined;
  const entries = Object.entries(input).filter(
    ([, value]) => value !== undefined && value !== null && value !== "",
  );
  return entries.length ? Object.fromEntries(entries) : undefined;
}

export function createHostDockerBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  origin?: () => string;
}): DesktopHostDocker {
  let saving = false;
  const permission = (action: "read" | "manage") => `host.docker/${action}`;

  function requireAccess(action: "read" | "manage"): void {
    if (options.signal.aborted || !options.active() || !options.can(permission(action))) {
      throw Object.assign(new Error("没有宿主机容器操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  async function send<T>(
    action: "read" | "manage",
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    parse: (value: unknown) => T,
    query?: object,
    body?: unknown,
    mutating = method !== "GET",
  ): Promise<T> {
    requireAccess(action);
    if (mutating && saving) {
      throw Object.assign(new Error("容器操作正在提交，请稍候"), {
        code: "BUSY",
        status: 409,
      });
    }
    if (mutating) saving = true;
    try {
      const result = await request<T>(
        requestUrl(path, queryValues(query)),
        {
          method,
          signal: options.signal,
          ...(body === undefined ? {} : { body: JSON.stringify(body) }),
        },
        (text) => parse(JSON.parse(text) as unknown),
      );
      requireAccess(action);
      return result;
    } finally {
      if (mutating) saving = false;
    }
  }

  const containerTarget = (id: string) => `/api/host/docker/containers/${encodeURIComponent(id)}`;
  const stackTarget = (name: string) => `/api/host/docker/stacks/${encodeURIComponent(name)}`;

  return {
    overview: () => send("read", "/api/host/docker/overview", "GET", parseHostDockerOverview),
    containers: (query) =>
      send("read", "/api/host/docker/containers", "GET", parseHostDockerContainerList, query),
    containerAction: (id, input) =>
      send(
        "manage",
        `${containerTarget(id)}/action`,
        "POST",
        parseHostDockerContainerActionResult,
        undefined,
        input,
        true,
      ),
    containerLogs: (id, query) =>
      send("read", `${containerTarget(id)}/logs`, "GET", parseHostDockerContainerLogs, query),
    createExecTicket: (id, input) =>
      send(
        "manage",
        `${containerTarget(id)}/exec-ticket`,
        "POST",
        (raw) => parseTerminalTicket(raw, options.origin?.()),
        undefined,
        input ?? {},
        false,
      ),
    stacks: () => send("read", "/api/host/docker/stacks", "GET", parseHostDockerStacks),
    readStack: (name) => send("read", stackTarget(name), "GET", parseHostDockerStackDetail),
    saveStack: (name, input) =>
      send("manage", stackTarget(name), "PUT", parseHostDockerStackDetail, undefined, input, true),
    startStackJob: (name, input) =>
      send(
        "manage",
        `${stackTarget(name)}/jobs`,
        "POST",
        parseHostDockerStreamJob,
        undefined,
        input,
        true,
      ),
    getStackJob: (jobId, afterSeq) =>
      send(
        "read",
        `/api/host/docker/stacks/jobs/${encodeURIComponent(jobId)}`,
        "GET",
        parseHostDockerStreamJob,
        afterSeq === undefined ? undefined : { afterSeq },
      ),
    images: () => send("read", "/api/host/docker/images", "GET", parseHostDockerImages),
    pullImage: (input) =>
      send(
        "manage",
        "/api/host/docker/images/pull",
        "POST",
        parseHostDockerStreamJob,
        undefined,
        input,
        true,
      ),
    getImageJob: (jobId, afterSeq) =>
      send(
        "read",
        `/api/host/docker/images/jobs/${encodeURIComponent(jobId)}`,
        "GET",
        parseHostDockerStreamJob,
        afterSeq === undefined ? undefined : { afterSeq },
      ),
    removeImage: (id, force) =>
      send(
        "manage",
        `/api/host/docker/images/${encodeURIComponent(id)}`,
        "DELETE",
        parseHostDockerRemoveImageResult,
        force === undefined ? undefined : { force },
        undefined,
        true,
      ),
    prune: (target) =>
      send(
        "manage",
        "/api/host/docker/prune",
        "POST",
        parseHostDockerPruneResult,
        undefined,
        { target },
        true,
      ),
    networks: () => send("read", "/api/host/docker/networks", "GET", parseHostDockerNetworks),
    volumes: () => send("read", "/api/host/docker/volumes", "GET", parseHostDockerVolumes),
  };
}
