import type { DesktopDevDatabase } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import JSONbig from "json-bigint";
import { request } from "../auth/api";
import { requestUrl, type RequestQueryValue } from "../auth/requestUrl";
import { canUseModulePermission } from "../desktop/moduleAccess";
import {
  parseDbConnection,
  parseDbConnectionList,
  parseDbConnectionTestResult,
  parseDbDeleteResult,
  parseDbExecuteResult,
  parseDbObjectList,
  parseDbSqliteInspectResult,
  parseDbTableDescription,
  parseDbTableRows,
  parseRedisCommandResult,
  parseRedisDeleteKeyResult,
  parseRedisKeyList,
  parseRedisKeyValue,
  parseRedisSaveKeyResult,
} from "./json";

const losslessJson = JSONbig({ strict: true, storeAsString: true });

export function canUseDevDatabase(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.devDatabase === true &&
    installed.devDatabase === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "dev.database/read") &&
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

export function createDevDatabaseBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopDevDatabase {
  function requireAccess(required: string | readonly string[]): void {
    const list = typeof required === "string" ? [required] : required;
    if (options.signal.aborted || !options.active() || !list.some((perm) => options.can(perm))) {
      throw Object.assign(new Error("没有 MistyBerry DB 操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  /**
   * Preserves server ApiError fields (including 428 db_write_confirmation_required)
   * without wrapping so the desktop host forwards status and code intact.
   */
  async function send<T>(
    required: string | readonly string[],
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    parse: (value: unknown) => T,
    query?: object,
    body?: unknown,
  ): Promise<T> {
    requireAccess(required);
    const result = await request<T>(
      requestUrl(path, queryValues(query)),
      {
        method,
        signal: options.signal,
        ...(body === undefined ? {} : { body: JSON.stringify(body) }),
      },
      (text) => parse(losslessJson.parse(text) as unknown),
    );
    requireAccess(required);
    return result;
  }

  const connectionTarget = (id: string) =>
    `/api/dev-agent/db/connections/${encodeURIComponent(id)}`;

  return {
    connections: () =>
      send("dev.database/read", "/api/dev-agent/db/connections", "GET", parseDbConnectionList),
    createConnection: (input) =>
      send(
        "dev.database/manage",
        "/api/dev-agent/db/connections",
        "POST",
        parseDbConnection,
        undefined,
        input,
      ),
    updateConnection: (id, input) =>
      send("dev.database/manage", connectionTarget(id), "PUT", parseDbConnection, undefined, input),
    deleteConnection: (id, version) =>
      send(
        "dev.database/manage",
        connectionTarget(id),
        "DELETE",
        parseDbDeleteResult,
        version === undefined ? undefined : { version },
      ),
    testConnection: (id) =>
      send(
        "dev.database/read",
        `${connectionTarget(id)}/test`,
        "POST",
        parseDbConnectionTestResult,
        undefined,
        {},
      ),
    inspectSqlite: (filePath) =>
      send(
        "dev.database/read",
        "/api/dev-agent/db/sqlite/inspect",
        "POST",
        parseDbSqliteInspectResult,
        undefined,
        { filePath },
      ),
    listObjects: (input) =>
      send(
        "dev.database/read",
        "/api/dev-agent/db/objects",
        "POST",
        parseDbObjectList,
        undefined,
        input,
      ),
    describeTable: (input) =>
      send(
        "dev.database/read",
        "/api/dev-agent/db/tables/describe",
        "POST",
        parseDbTableDescription,
        undefined,
        input,
      ),
    browseTableRows: (input) =>
      send(
        ["dev.database/read", "dev.database/query"],
        "/api/dev-agent/db/tables/rows",
        "POST",
        parseDbTableRows,
        undefined,
        input,
      ),
    execute: (input) =>
      send(
        ["dev.database/query", "dev.database/write"],
        "/api/dev-agent/db/execute",
        "POST",
        parseDbExecuteResult,
        undefined,
        input,
      ),
    redisKeys: (id, query) =>
      send(
        "dev.database/read",
        `${connectionTarget(id)}/redis/keys`,
        "GET",
        parseRedisKeyList,
        query,
      ),
    redisGetKey: (id, key) =>
      send("dev.database/read", `${connectionTarget(id)}/redis/key`, "GET", parseRedisKeyValue, {
        key,
      }),
    redisSaveKey: (id, input) =>
      send(
        "dev.database/write",
        `${connectionTarget(id)}/redis/key`,
        "PUT",
        parseRedisSaveKeyResult,
        undefined,
        input,
      ),
    redisDeleteKey: (id, input) =>
      send(
        "dev.database/write",
        `${connectionTarget(id)}/redis/key/delete`,
        "POST",
        parseRedisDeleteKeyResult,
        undefined,
        input,
      ),
    redisCommand: (id, input) =>
      send(
        ["dev.database/query", "dev.database/write"],
        `${connectionTarget(id)}/redis/command`,
        "POST",
        parseRedisCommandResult,
        undefined,
        input,
      ),
  };
}
