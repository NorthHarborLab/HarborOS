import { locale } from "./locale";
import type {
  createDesktopClient,
  DesktopAppBackendRequest,
  DesktopDbBrowseRowsInput,
  DesktopDbConnectionTestResult,
  DesktopDbDescribeTableInput,
  DesktopDbExecuteInput,
  DesktopDbExecuteResult,
  DesktopDbListObjectsInput,
  DesktopDbObjectList,
  DesktopDbSqliteInspectResult,
  DesktopDbTableDescription,
  DesktopDbTableRows,
  DesktopRedisCommandInput,
  DesktopRedisCommandResult,
  DesktopRedisDeleteKeyInput,
  DesktopRedisKeyList,
  DesktopRedisKeysQuery,
  DesktopRedisKeyValue,
  DesktopRedisSaveKeyInput,
} from "@mistyberry/desktop-sdk";
import type {
  DesktopDbAvailableSecret,
  DesktopDbConnection,
  DesktopDbConnectionInput,
  DesktopDbConnectionUpdateInput,
} from "./definitions/types";

export type MistyBerryDesktopClient = ReturnType<typeof createDesktopClient>;

// The desktop contract calls the field sqliteFilePath. It only carries an opaque grant token.
export function createDbStudioApi(client: MistyBerryDesktopClient) {
  async function request<T>(
    path: string,
    body?: unknown,
    method: DesktopAppBackendRequest["method"] = "POST",
    query?: DesktopAppBackendRequest["query"],
  ): Promise<T> {
    const { status, bodyText } = await client.appBackend.request({
      method,
      path,
      body,
      query,
      headers: { "Accept-Language": locale.value },
    });
    if (status < 200 || status >= 300) {
      let error: { code?: string; message?: string } = {};
      try {
        error = JSON.parse(bodyText);
      } catch {
        // Gateway failures may have no JSON body. Preserve HTTP 428 for the confirmation dialog.
      }
      throw Object.assign(new Error(error?.message || "HTTP " + status), {
        status,
        code: error?.code,
      });
    }
    return JSON.parse(bodyText) as T;
  }
  const connection = (id: string) => "/connections/" + encodeURIComponent(id);
  const redis = (id: string) => connection(id) + "/redis/";
  return {
    copyText: (text: string) => client.clipboard.writeText(text),
    pickSecret: () => client.dialogs.pickSecret?.({ allowCreate: true }),
    async listSecrets(): Promise<DesktopDbAvailableSecret[]> {
      const raw = await request<unknown>("/v2/secrets", undefined, "GET");
      const list = Array.isArray(raw)
        ? raw
        : raw && typeof raw === "object" && Array.isArray((raw as { items?: unknown }).items)
          ? ((raw as { items: unknown[] }).items ?? [])
          : [];
      return list
        .map((entry): DesktopDbAvailableSecret | null => {
          if (!entry || typeof entry !== "object") return null;
          const rec = entry as Record<string, unknown>;
          const secretKey = typeof rec.secretKey === "string" ? rec.secretKey.trim() : "";
          if (!secretKey) return null;
          const name =
            typeof rec.name === "string" && rec.name.trim() ? rec.name.trim() : secretKey;
          const category = typeof rec.category === "string" ? rec.category : "app";
          const description = typeof rec.description === "string" ? rec.description : "";
          const updatedAtMs =
            typeof rec.updatedAtMs === "number" && Number.isFinite(rec.updatedAtMs)
              ? rec.updatedAtMs
              : 0;
          const scope =
            rec.scope === "personal" || secretKey.startsWith("personal:") ? "personal" : "service";
          return {
            secretKey,
            name,
            category,
            description,
            updatedAtMs,
            scope,
          };
        })
        .filter((item): item is DesktopDbAvailableSecret => item !== null);
    },
    pickSqlite: () => client.dialogs.openFile({ accept: [".db", ".sqlite", ".sqlite3"] }),
    readScript: (grantToken: string) => request<{ text: string }>("/sql/script", { grantToken }),
    listConnections: () =>
      request<{ items: DesktopDbConnection[]; total: number }>("/connections", undefined, "GET"),
    createConnection: (input: DesktopDbConnectionInput) =>
      request<DesktopDbConnection>("/connections", input),
    updateConnection: (id: string, input: DesktopDbConnectionUpdateInput) =>
      request<DesktopDbConnection>(connection(id), input, "PUT"),
    deleteConnection: (id: string, version?: number) =>
      request<{ deleted: boolean }>(connection(id), undefined, "DELETE", { version }),
    testConnection: (id: string) =>
      request<DesktopDbConnectionTestResult>(connection(id) + "/test"),
    inspectSqlite: (grantToken: string) =>
      request<DesktopDbSqliteInspectResult>("/sqlite/inspect", { grantToken }),
    listObjects: (input: DesktopDbListObjectsInput) =>
      request<DesktopDbObjectList>("/objects", input),
    describeTable: (input: DesktopDbDescribeTableInput) =>
      request<DesktopDbTableDescription>("/tables/describe", input),
    browseTableRows: (input: DesktopDbBrowseRowsInput) =>
      request<DesktopDbTableRows>("/tables/rows", input),
    executeSql: (input: DesktopDbExecuteInput) =>
      request<DesktopDbExecuteResult>("/sql/execute", input),
    redisKeys: (id: string, query?: DesktopRedisKeysQuery) =>
      request<DesktopRedisKeyList>(redis(id) + "keys", query ?? {}),
    redisGetKey: (id: string, key: string) =>
      request<DesktopRedisKeyValue>(redis(id) + "get", { key }),
    redisSaveKey: (id: string, input: DesktopRedisSaveKeyInput) =>
      request<{ saved: boolean; key: string }>(redis(id) + "save", input),
    redisDeleteKey: (id: string, input: DesktopRedisDeleteKeyInput) =>
      request<{ deleted: boolean }>(redis(id) + "delete", input),
    redisCommand: (id: string, input: DesktopRedisCommandInput) =>
      request<DesktopRedisCommandResult>(redis(id) + "command", input),
  };
}

export type DbStudioApi = ReturnType<typeof createDbStudioApi>;
