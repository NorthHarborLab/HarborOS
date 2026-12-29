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
} from "@harbor/desktop-sdk";
import type {
  DesktopDbConnection,
  DesktopDbConnectionInput,
  DesktopDbConnectionUpdateInput,
} from "./definitions/types";

export type HarborDesktopClient = ReturnType<typeof createDesktopClient>;

// The desktop contract calls the field sqliteFilePath. It only carries an opaque grant token.
export function createDbStudioApi(client: HarborDesktopClient) {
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
