import { DESKTOP_CHANNEL } from "@desktop/contracts";
import { parseCatalog, type AppManifest } from "@desktop/core";
import { createDesktopClient, createDesktopHost } from "@desktop/sdk";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { ApiError, request } from "../auth/api";
import { canUseDevDatabase, createDevDatabaseBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "dev.database/read";
const query = "dev.database/query";
const write = "dev.database/write";
const manage = "dev.database/manage";

const app: AppManifest = {
  id: "database-studio",
  name: "MistyBerry DB",
  description: "面向 SQLite、PostgreSQL、MySQL 与 Redis 的统一数据工作台",
  icon: "Database",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/database-studio/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [query, write, manage],
  devDatabase: true,
  defaultSize: { width: 1380, height: 860 },
  minSize: { width: 960, height: 600 },
};

beforeEach(() => vi.resetAllMocks());
afterEach(() => vi.unstubAllGlobals());

describe("devDatabase shell bridge", () => {
  it("uses the database app grant for the SQLite picker", () => {
    const local = "storage.local-file/read";
    const picker = { ...app, optionalPermissions: [local] };
    expect(canUseDevDatabase(picker, picker, [read, local], local)).toBe(true);
    expect(canUseDevDatabase(picker, picker, [read], local)).toBe(true);
    expect(canUseDevDatabase(picker, picker, [local], local)).toBe(false);
    expect(canUseDevDatabase(picker, app, [read, local], local)).toBe(true);
    expect(canUseDevDatabase(app, picker, [read, local], local)).toBe(true);
  });

  it("checks the devDatabase capability and app grant across all 15 endpoints", async () => {
    expect(canUseDevDatabase(app, app, [read], read)).toBe(true);
    expect(canUseDevDatabase(app, app, [read], query)).toBe(true);
    expect(canUseDevDatabase(app, app, [read, query], query)).toBe(true);
    expect(canUseDevDatabase(app, { ...app, devDatabase: false }, [read, manage], read)).toBe(
      false,
    );

    const parsedCatalog = parseCatalog(
      { apps: [app] },
      {
        environment: "dev",
        catalogUrl: "http://10.99.0.5:8080/api/identity/auth/desktop-catalog",
        allowedAppOrigins: ["http://10.99.0.5:8081"],
      },
      "http://10.99.0.5:8080",
    );
    expect(parsedCatalog[0]?.devDatabase).toBe(true);

    const signal = new AbortController().signal;
    const granted = new Set<string>([read]);
    const bridge = createDevDatabaseBridge({
      signal,
      active: () => true,
      can: (p) => granted.has(p),
    });

    await expect(bridge.createConnection({ name: "PG", engine: "postgres" })).rejects.toMatchObject(
      {
        code: "FORBIDDEN",
        status: 403,
      },
    );
    await expect(
      bridge.execute({ connectionId: "188000000000000101", sql: "SELECT 1;" }),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(
      bridge.redisSaveKey("188000000000000201", { key: "k", keyType: "string", stringValue: "v" }),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    const connId = "188000000000000101";
    const redisId = "188000000000000201";
    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      if (path === "/api/dev-agent/db/connections" && options?.method === "GET") {
        return parser!(
          `{"canQuery":true,"canWrite":true,"canManage":true,"secretReferences":["secrets/db/pg"],"items":[{"id":${connId},"name":"MistyBerry PG","engine":"postgres","host":"127.0.0.1","port":5432,"database":"mistyberry","username":"postgres","passwordSecretReference":"secrets/db/pg","sqliteFilePath":null,"redisDatabase":null,"sslMode":"prefer","readOnly":true,"version":1,"createdAt":"2026-12-20T00:00:00Z","updatedAt":"2026-12-20T00:00:00Z"}],"total":1}`,
        ) as never;
      }
      if (path === "/api/dev-agent/db/connections" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            id: connId,
            name: "MistyBerry PG",
            engine: "postgres",
            host: "127.0.0.1",
            port: 5432,
            database: "mistyberry",
            username: "postgres",
            passwordSecretReference: "secrets/db/pg",
            sqliteFilePath: null,
            redisDatabase: null,
            sslMode: "prefer",
            readOnly: true,
            version: 1,
            createdAt: "2026-12-20T00:00:00Z",
            updatedAt: "2026-12-20T00:00:00Z",
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/db/connections/${connId}` && options?.method === "PUT") {
        return parser!(
          JSON.stringify({
            id: connId,
            name: "MistyBerry PG RW",
            engine: "postgres",
            host: "127.0.0.1",
            port: 5432,
            database: "mistyberry",
            username: "postgres",
            passwordSecretReference: "secrets/db/pg",
            sqliteFilePath: null,
            redisDatabase: null,
            sslMode: "prefer",
            readOnly: false,
            version: 2,
            createdAt: "2026-12-20T00:00:00Z",
            updatedAt: "2026-12-20T00:01:00Z",
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/db/connections/${connId}?version=2` &&
        options?.method === "DELETE"
      ) {
        return parser!(JSON.stringify({ deleted: true })) as never;
      }
      if (path === `/api/dev-agent/db/connections/${connId}/test` && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            reachable: true,
            engine: "postgres",
            serverVersion: "17.2",
            latencyMs: 3,
            readOnly: false,
            message: "OK",
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/db/sqlite/inspect" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            filePath: "/var/lib/mistyberry/identity.db",
            fileName: "identity.db",
            sizeBytes: 131072,
            writableByProcess: true,
            existingConnectionId: null,
            tables: [{ name: "accounts", schema: "main", kind: "table", estimatedRows: 12 }],
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/db/objects" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            engine: "postgres",
            schemas: ["public"],
            items: [{ name: "accounts", schema: "public", kind: "table", estimatedRows: 42 }],
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/db/tables/describe" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            schema: "public",
            table: "accounts",
            ddl: "CREATE TABLE accounts (id bigint primary key);",
            columns: [
              {
                name: "id",
                dataType: "bigint",
                nullable: false,
                isPrimaryKey: true,
                defaultValue: null,
              },
            ],
            indexes: [{ name: "accounts_pkey", unique: true, columns: ["id"] }],
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/db/tables/rows" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            columns: [
              { name: "id", dataType: "bigint" },
              { name: "username", dataType: "text" },
            ],
            rows: [["188000000000000001", "hope"]],
            total: 1,
            page: 1,
            pageSize: 50,
            durationMs: 4,
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/db/execute" && options?.method === "POST") {
        const body = JSON.parse(String(options.body)) as { confirmWrite?: boolean; sql: string };
        if (!body.confirmWrite) {
          throw new ApiError(
            428,
            "db_write_confirmation_required",
            "该语句将修改目标数据库，请二次确认后执行",
          );
        }
        return parser!(
          JSON.stringify({
            classification: "write",
            durationMs: 6,
            totalAffectedRows: 1,
            resultSets: [
              {
                title: "Statement 1",
                columns: [],
                rows: [],
                rowCount: 0,
                truncated: false,
                affectedRows: 1,
                message: "1 row affected",
              },
            ],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/db/connections/${redisId}/redis/keys?cursor=0&count=100` &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            cursor: "0",
            serverInfoSummary: "Redis 7.4.1",
            dbSize: 1,
            items: [{ key: "session:1", keyType: "string", ttlSeconds: null }],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/db/connections/${redisId}/redis/key?key=session%3A1` &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            key: "session:1",
            keyType: "string",
            ttlSeconds: null,
            size: 5,
            stringValue: "ready",
            entries: [],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/db/connections/${redisId}/redis/key` &&
        options?.method === "PUT"
      ) {
        return parser!(JSON.stringify({ saved: true, key: "session:1" })) as never;
      }
      if (
        path === `/api/dev-agent/db/connections/${redisId}/redis/key/delete` &&
        options?.method === "POST"
      ) {
        return parser!(JSON.stringify({ deleted: true })) as never;
      }
      if (
        path === `/api/dev-agent/db/connections/${redisId}/redis/command` &&
        options?.method === "POST"
      ) {
        return parser!(
          JSON.stringify({ command: "PING", isWrite: false, durationMs: 1, output: "PONG" }),
        ) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const connections = await bridge.connections();
    expect(connections.items[0]?.id).toBe(connId);

    const tested = await bridge.testConnection(connId);
    expect(tested.serverVersion).toBe("17.2");

    const sqlite = await bridge.inspectSqlite("/var/lib/mistyberry/identity.db");
    expect(sqlite.tables[0]?.name).toBe("accounts");

    const objects = await bridge.listObjects({ connectionId: connId });
    expect(objects.items[0]?.estimatedRows).toBe(42);

    const desc = await bridge.describeTable({ connectionId: connId, table: "accounts" });
    expect(desc.columns[0]?.isPrimaryKey).toBe(true);

    // browseTableRows is permitted with dev.database/read alone.
    const rows = await bridge.browseTableRows({
      connectionId: connId,
      table: "accounts",
      page: 1,
      pageSize: 50,
    });
    expect(rows.rows).toEqual([["188000000000000001", "hope"]]);

    const keys = await bridge.redisKeys(redisId, { cursor: "0", count: 100 });
    expect(keys.items[0]?.ttlSeconds).toBeNull();
    const keyVal = await bridge.redisGetKey(redisId, "session:1");
    expect(keyVal.stringValue).toBe("ready");

    granted.add(manage);
    granted.add(query);
    granted.add(write);

    expect((await bridge.createConnection({ name: "MistyBerry PG", engine: "postgres" })).id).toBe(
      connId,
    );
    expect(
      (
        await bridge.updateConnection(connId, {
          name: "MistyBerry PG RW",
          engine: "postgres",
          version: 1,
        })
      ).version,
    ).toBe(2);
    expect((await bridge.deleteConnection(connId, 2)).deleted).toBe(true);
    expect(
      (
        await bridge.redisSaveKey(redisId, {
          key: "session:1",
          keyType: "string",
          stringValue: "x",
        })
      ).saved,
    ).toBe(true);
    expect((await bridge.redisDeleteKey(redisId, { key: "session:1" })).deleted).toBe(true);
    expect((await bridge.redisCommand(redisId, { commandLine: "PING" })).output).toBe("PONG");

    await expect(
      bridge.execute({ connectionId: connId, sql: "DELETE FROM accounts WHERE id = 1;" }),
    ).rejects.toMatchObject({
      code: "db_write_confirmation_required",
      status: 428,
    });

    const confirmed = await bridge.execute({
      connectionId: connId,
      sql: "DELETE FROM accounts WHERE id = 1;",
      confirmWrite: true,
    });
    expect(confirmed.totalAffectedRows).toBe(1);
  });

  it("preserves 428 db_write_confirmation_required across the iframe postMessage boundary", async () => {
    const bus = Object.assign(new EventTarget(), { setTimeout });
    vi.stubGlobal("window", bus);
    const bootstrap = {
      hostOrigin: "https://desktop.example",
      instanceId: "inst-db",
      sessionId: "sess-db",
      generation: 1,
    };

    const moduleWindow = {
      postMessage(data: unknown, targetOrigin: string) {
        if (targetOrigin !== "https://module.example") return;
        const event = new Event("message");
        Object.assign(event, { data, origin: bootstrap.hostOrigin, source: hostWindow });
        bus.dispatchEvent(event);
      },
    } as unknown as Window;

    const hostWindow = {
      postMessage(data: unknown, targetOrigin: string) {
        if (targetOrigin !== bootstrap.hostOrigin) return;
        const event = new Event("message");
        Object.assign(event, { data, origin: "https://module.example", source: moduleWindow });
        bus.dispatchEvent(event);
      },
    } as unknown as Window;

    vi.mocked(request).mockRejectedValueOnce(
      new ApiError(428, "db_write_confirmation_required", "需要确认写入"),
    );

    const bridge = createDevDatabaseBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
    });

    const host = createDesktopHost({
      targetWindow: moduleWindow,
      targetOrigin: "https://module.example",
      context: {
        accountId: "188000000000000001",
        environmentId: "dev",
        appId: "database-studio",
        instanceId: bootstrap.instanceId,
        sessionId: bootstrap.sessionId,
        generation: bootstrap.generation,
      },
      storage: {
        get: vi.fn(),
        set: vi.fn(),
        remove: vi.fn(),
        list: vi.fn(),
        batch: vi.fn(),
        clear: vi.fn(),
        status: vi.fn(),
      },
      permissions: { can: () => true },
      devDatabase: bridge,
      window: {
        setTitle: vi.fn(),
        setDirty: vi.fn(),
        focus: vi.fn(),
        close: vi.fn(),
        open: vi.fn(),
      },
    });

    const client = createDesktopClient({
      bootstrap,
      hostOrigin: bootstrap.hostOrigin,
      hostWindow,
    });

    expect(DESKTOP_CHANNEL).toBe("mistyberry.desktop.v1");
    await expect(
      client.devDatabase.execute({
        connectionId: "188000000000000101",
        sql: "DROP TABLE demo;",
      }),
    ).rejects.toMatchObject({
      code: "db_write_confirmation_required",
      status: 428,
      message: "需要确认写入",
    });

    client.destroy();
    host.destroy();
  });
});
