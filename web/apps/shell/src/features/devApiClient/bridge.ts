import type { DesktopDevApiClient } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import JSONbig from "json-bigint";
import { request } from "../auth/api";
import { requestUrl, type RequestQueryValue } from "../auth/requestUrl";
import { canUseModulePermission } from "../desktop/moduleAccess";
import {
  parseApiClearHistoryResult,
  parseApiCollection,
  parseApiDeleteResult,
  parseApiEnvironment,
  parseApiExportHttpResult,
  parseApiHistoryDetail,
  parseApiRequest,
  parseApiSendResult,
  parseApiStreamTicket,
  parseApiWorkspace,
} from "./json";

const losslessJson = JSONbig({ strict: true, storeAsString: true });

export function canUseDevApiClient(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.devApiClient === true &&
    installed.devApiClient === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "dev.api/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

function queryValues(input?: object): Record<string, RequestQueryValue> | undefined {
  if (!input) return undefined;
  const entries = Object.entries(input).filter(
    ([, value]) => value !== undefined && value !== null,
  );
  return entries.length ? Object.fromEntries(entries) : undefined;
}

export function createDevApiClientBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  origin?: () => string;
}): DesktopDevApiClient {
  const basePath = "/api/dev-agent/api-client";

  function requireAccess(permission: string): void {
    if (options.signal.aborted || !options.active() || !options.can(permission)) {
      throw Object.assign(new Error("没有接口调试台操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  async function send<T>(
    permission: string,
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    parse: (value: unknown) => T,
    query?: object,
    body?: unknown,
  ): Promise<T> {
    requireAccess(permission);
    const result = await request<T>(
      requestUrl(path, queryValues(query)),
      {
        method,
        signal: options.signal,
        ...(body === undefined ? {} : { body: JSON.stringify(body) }),
      },
      (text) => parse(losslessJson.parse(text) as unknown),
    );
    requireAccess(permission);
    return result;
  }

  return {
    workspace: () => send("dev.api/read", `${basePath}/workspace`, "GET", parseApiWorkspace),
    createCollection: (input) =>
      send(
        "dev.api/manage",
        `${basePath}/collections`,
        "POST",
        parseApiCollection,
        undefined,
        input,
      ),
    updateCollection: (id, input) =>
      send(
        "dev.api/manage",
        `${basePath}/collections/${encodeURIComponent(id)}`,
        "PUT",
        parseApiCollection,
        undefined,
        input,
      ),
    deleteCollection: (id, version) =>
      send(
        "dev.api/manage",
        `${basePath}/collections/${encodeURIComponent(id)}`,
        "DELETE",
        parseApiDeleteResult,
        version === undefined ? undefined : { version },
      ),
    createRequest: (input) =>
      send("dev.api/manage", `${basePath}/requests`, "POST", parseApiRequest, undefined, input),
    updateRequest: (id, input) =>
      send(
        "dev.api/manage",
        `${basePath}/requests/${encodeURIComponent(id)}`,
        "PUT",
        parseApiRequest,
        undefined,
        input,
      ),
    deleteRequest: (id, version) =>
      send(
        "dev.api/manage",
        `${basePath}/requests/${encodeURIComponent(id)}`,
        "DELETE",
        parseApiDeleteResult,
        version === undefined ? undefined : { version },
      ),
    createEnvironment: (input) =>
      send(
        "dev.api/manage",
        `${basePath}/environments`,
        "POST",
        parseApiEnvironment,
        undefined,
        input,
      ),
    updateEnvironment: (id, input) =>
      send(
        "dev.api/manage",
        `${basePath}/environments/${encodeURIComponent(id)}`,
        "PUT",
        parseApiEnvironment,
        undefined,
        input,
      ),
    deleteEnvironment: (id, version) =>
      send(
        "dev.api/manage",
        `${basePath}/environments/${encodeURIComponent(id)}`,
        "DELETE",
        parseApiDeleteResult,
        version === undefined ? undefined : { version },
      ),
    send: (input) =>
      send("dev.api/execute", `${basePath}/send`, "POST", parseApiSendResult, undefined, input),
    historyDetail: (id) =>
      send(
        "dev.api/read",
        `${basePath}/history/${encodeURIComponent(id)}`,
        "GET",
        parseApiHistoryDetail,
      ),
    clearHistory: () =>
      send("dev.api/execute", `${basePath}/history`, "DELETE", parseApiClearHistoryResult),
    createStreamTicket: (input) =>
      send(
        "dev.api/execute",
        `${basePath}/stream-ticket`,
        "POST",
        (raw) => parseApiStreamTicket(raw, options.origin?.()),
        undefined,
        input,
      ),
    importHttp: (input) =>
      send(
        "dev.api/manage",
        `${basePath}/import-http`,
        "POST",
        parseApiCollection,
        undefined,
        input,
      ),
    exportHttp: (input) =>
      send(
        "dev.api/manage",
        `${basePath}/export-http`,
        "POST",
        parseApiExportHttpResult,
        undefined,
        input,
      ),
  };
}
