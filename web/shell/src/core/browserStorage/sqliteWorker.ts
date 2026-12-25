/// <reference lib="webworker" />
import sqlite3InitModule from "@sqlite.org/sqlite-wasm";
import type { StoredCacheEntry } from "./types";

interface WorkerRequest {
  id: number;
  accountId: string;
  method: "init" | "getAll" | "set" | "remove" | "replaceAll" | "deleteApp" | "clearAll";
  args?: unknown[];
}

interface SqliteDbLike {
  exec(options: {
    sql: string;
    bind?: unknown[];
    rowMode?: "object";
    resultRows?: Record<string, unknown>[];
  }): void;
  close(): void;
}

const dbs = new Map<string, Promise<SqliteDbLike>>();

async function openSqliteDb(accountId: string): Promise<SqliteDbLike> {
  const safeId = accountId.replace(/[^a-zA-Z0-9_-]/g, "_");
  const sqlite3 = await sqlite3InitModule();
  if (!sqlite3.installOpfsSAHPoolVfs) {
    throw new Error("OPFS SAHPool VFS is unavailable");
  }
  const poolUtil = await sqlite3.installOpfsSAHPoolVfs({
    name: `harbor-sah-${safeId}`,
    initialCapacity: 6,
  });
  const db = new poolUtil.OpfsSAHPoolDb(`/harbor-cache-${safeId}.sqlite3`) as unknown as SqliteDbLike;
  db.exec({
    sql: `
      CREATE TABLE IF NOT EXISTS entries (
        app_id TEXT NOT NULL,
        entry_key TEXT NOT NULL,
        value_json TEXT NOT NULL,
        revision INTEGER NOT NULL,
        updated_at_ms INTEGER NOT NULL,
        PRIMARY KEY (app_id, entry_key)
      );
      CREATE INDEX IF NOT EXISTS idx_entries_app ON entries(app_id);
    `,
  });
  return db;
}

function getDb(accountId: string): Promise<SqliteDbLike> {
  let promise = dbs.get(accountId);
  if (!promise) {
    promise = openSqliteDb(accountId);
    dbs.set(accountId, promise);
  }
  return promise;
}

self.onmessage = async (event: MessageEvent<WorkerRequest>) => {
  const { id, accountId, method, args = [] } = event.data;
  try {
    const db = await getDb(accountId);
    let result: unknown = null;

    if (method === "init") {
      result = { ok: true };
    } else if (method === "getAll") {
      const rows: Record<string, unknown>[] = [];
      db.exec({
        sql: "SELECT app_id, entry_key, value_json, revision, updated_at_ms FROM entries",
        rowMode: "object",
        resultRows: rows,
      });
      result = rows.map(
        (r): StoredCacheEntry => ({
          appId: String(r.app_id),
          key: String(r.entry_key),
          valueJson: String(r.value_json),
          revision: Number(r.revision),
          updatedAtMs: Number(r.updated_at_ms),
        }),
      );
    } else if (method === "set") {
      const [appId, key, valueJson, revision, updatedAtMs] = args as [string, string, string, number, number];
      db.exec({
        sql: `
          INSERT INTO entries (app_id, entry_key, value_json, revision, updated_at_ms)
          VALUES (?, ?, ?, ?, ?)
          ON CONFLICT (app_id, entry_key) DO UPDATE SET
            value_json = excluded.value_json,
            revision = excluded.revision,
            updated_at_ms = excluded.updated_at_ms
        `,
        bind: [appId, key, valueJson, revision, updatedAtMs],
      });
    } else if (method === "remove") {
      const [appId, key] = args as [string, string];
      db.exec({
        sql: "DELETE FROM entries WHERE app_id = ? AND entry_key = ?",
        bind: [appId, key],
      });
    } else if (method === "replaceAll") {
      const [entries] = args as [StoredCacheEntry[]];
      db.exec({ sql: "BEGIN IMMEDIATE" });
      try {
        db.exec({ sql: "DELETE FROM entries" });
        for (const item of entries) {
          db.exec({
            sql: "INSERT INTO entries (app_id, entry_key, value_json, revision, updated_at_ms) VALUES (?, ?, ?, ?, ?)",
            bind: [item.appId, item.key, item.valueJson, item.revision, item.updatedAtMs],
          });
        }
        db.exec({ sql: "COMMIT" });
      } catch (err) {
        db.exec({ sql: "ROLLBACK" });
        throw err;
      }
    } else if (method === "deleteApp") {
      const [appId] = args as [string];
      db.exec({
        sql: "DELETE FROM entries WHERE app_id = ?",
        bind: [appId],
      });
    } else if (method === "clearAll") {
      db.exec({ sql: "DELETE FROM entries" });
    }

    self.postMessage({ id, ok: true, result });
  } catch (err) {
    self.postMessage({
      id,
      ok: false,
      error: err instanceof Error ? err.message : "SQLite worker error",
    });
  }
};
