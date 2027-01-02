import type { DesktopDevDatabase } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { createDevDatabaseClient, dispatchDevDatabase } from "./devDatabase";

function service(): DesktopDevDatabase {
  return {
    connections: vi.fn(),
    createConnection: vi.fn(),
    updateConnection: vi.fn(),
    deleteConnection: vi.fn(),
    testConnection: vi.fn(),
    inspectSqlite: vi.fn(),
    listObjects: vi.fn(),
    describeTable: vi.fn(),
    browseTableRows: vi.fn(),
    execute: vi.fn(),
    redisKeys: vi.fn(),
    redisGetKey: vi.fn(),
    redisSaveKey: vi.fn(),
    redisDeleteKey: vi.fn(),
    redisCommand: vi.fn(),
  };
}

describe("devDatabase iframe protocol", () => {
  it("forwards all 15 typed database and Redis operations across the protocol boundary", async () => {
    const capability = service();
    const client = createDevDatabaseClient(
      async (method, params) => (await dispatchDevDatabase(method, params, capability)) as never,
    );

    await client.connections();
    expect(capability.connections).toHaveBeenCalledOnce();

    await client.createConnection({
      name: "MistyBerry PG",
      engine: "postgres",
      host: "127.0.0.1",
      port: 5432,
      database: "mistyberry",
      username: "postgres",
      passwordSecretReference: "secrets/db/pg",
      sslMode: "prefer",
      readOnly: true,
    });
    expect(capability.createConnection).toHaveBeenCalledOnce();

    await client.updateConnection("188000000000000101", {
      name: "MistyBerry PG RW",
      engine: "postgres",
      host: "127.0.0.1",
      port: 5432,
      readOnly: false,
      version: 2,
    });
    expect(capability.updateConnection).toHaveBeenCalledWith("188000000000000101", {
      name: "MistyBerry PG RW",
      engine: "postgres",
      host: "127.0.0.1",
      port: 5432,
      readOnly: false,
      version: 2,
    });

    await client.deleteConnection("188000000000000101", 3);
    expect(capability.deleteConnection).toHaveBeenCalledWith("188000000000000101", 3);
    await client.deleteConnection("188000000000000102");
    expect(capability.deleteConnection).toHaveBeenLastCalledWith("188000000000000102");

    await client.testConnection("188000000000000101");
    expect(capability.testConnection).toHaveBeenCalledWith("188000000000000101");

    await client.inspectSqlite("/var/lib/mistyberry/identity.db");
    expect(capability.inspectSqlite).toHaveBeenCalledWith("/var/lib/mistyberry/identity.db");

    await client.listObjects({ connectionId: "188000000000000101", schema: "public" });
    expect(capability.listObjects).toHaveBeenCalledWith({
      connectionId: "188000000000000101",
      schema: "public",
    });

    await client.describeTable({ sqliteFilePath: "/tmp/app.db", schema: "main", table: "users" });
    expect(capability.describeTable).toHaveBeenCalledWith({
      sqliteFilePath: "/tmp/app.db",
      schema: "main",
      table: "users",
    });

    await client.browseTableRows({
      connectionId: "188000000000000101",
      table: "accounts",
      page: 1,
      pageSize: 50,
      sortColumn: "id",
      sortOrder: "desc",
      filterColumn: "status",
      filterOperator: "eq",
      filterValue: "active",
    });
    expect(capability.browseTableRows).toHaveBeenCalledOnce();

    await client.execute({
      connectionId: "188000000000000101",
      sql: "UPDATE accounts SET display_name = 'Hope' WHERE id = 1;",
      maxRows: 500,
      timeoutSeconds: 30,
      confirmWrite: true,
    });
    expect(capability.execute).toHaveBeenCalledWith({
      connectionId: "188000000000000101",
      sql: "UPDATE accounts SET display_name = 'Hope' WHERE id = 1;",
      maxRows: 500,
      timeoutSeconds: 30,
      confirmWrite: true,
    });

    await client.redisKeys("188000000000000201", { cursor: "0", pattern: "session:*", count: 200 });
    expect(capability.redisKeys).toHaveBeenCalledWith("188000000000000201", {
      cursor: "0",
      pattern: "session:*",
      count: 200,
    });

    await client.redisGetKey("188000000000000201", "session:1");
    expect(capability.redisGetKey).toHaveBeenCalledWith("188000000000000201", "session:1");

    await client.redisSaveKey("188000000000000201", {
      key: "session:1",
      keyType: "hash",
      entries: [{ field: "uid", value: "1001", score: null }],
      ttlSeconds: 3600,
      confirmWrite: true,
    });
    expect(capability.redisSaveKey).toHaveBeenCalledOnce();

    await client.redisDeleteKey("188000000000000201", { key: "session:1", confirmWrite: true });
    expect(capability.redisDeleteKey).toHaveBeenCalledWith("188000000000000201", {
      key: "session:1",
      confirmWrite: true,
    });

    await client.redisCommand("188000000000000201", { commandLine: "INFO server" });
    expect(capability.redisCommand).toHaveBeenCalledWith("188000000000000201", {
      commandLine: "INFO server",
    });
  });

  it("rejects invalid engines, missing targets and out-of-range limits", async () => {
    const capability = service();
    for (const [method, params] of [
      ["devDatabase.createConnection", { input: { name: "bad", engine: "oracle" } }],
      ["devDatabase.listObjects", { input: { schema: "public" } }],
      [
        "devDatabase.execute",
        { input: { connectionId: "188000000000000101", sql: "SELECT 1", maxRows: 20_000 } },
      ],
      [
        "devDatabase.execute",
        { input: { connectionId: "188000000000000101", sql: "SELECT 1", timeoutSeconds: 500 } },
      ],
      ["devDatabase.redisKeys", { id: "188000000000000201", query: { cursor: "abc" } }],
    ] as const) {
      await expect(dispatchDevDatabase(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
  });

  it("fails closed when devDatabase capability is not bound", async () => {
    await expect(
      dispatchDevDatabase("devDatabase.connections", {}, undefined),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
