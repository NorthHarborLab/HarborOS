import { locale } from "./locale";
import type {
  ApiClientDesktopClient,
  DesktopApiClearHistoryResult,
  DesktopApiCollection,
  DesktopApiCollectionInput,
  DesktopApiCollectionUpdateInput,
  DesktopApiDeleteResult,
  DesktopApiEnvironment,
  DesktopApiEnvironmentInput,
  DesktopApiEnvironmentUpdateInput,
  DesktopApiExportHttpInput,
  DesktopApiExportHttpResult,
  DesktopApiHistoryDetail,
  DesktopApiImportHttpInput,
  DesktopApiRequest,
  DesktopApiRequestInput,
  DesktopApiRequestUpdateInput,
  DesktopApiSendInput,
  DesktopApiSendResult,
  DesktopApiStreamTicketInput,
  DesktopApiWorkspace,
} from "./definitions/types";

export interface ApiClientModuleApi {
  workspace(): Promise<DesktopApiWorkspace>;
  createCollection(input: DesktopApiCollectionInput): Promise<DesktopApiCollection>;
  updateCollection(
    id: string,
    input: DesktopApiCollectionUpdateInput,
  ): Promise<DesktopApiCollection>;
  deleteCollection(id: string, version?: number): Promise<DesktopApiDeleteResult>;
  createRequest(input: DesktopApiRequestInput): Promise<DesktopApiRequest>;
  updateRequest(id: string, input: DesktopApiRequestUpdateInput): Promise<DesktopApiRequest>;
  deleteRequest(id: string, version?: number): Promise<DesktopApiDeleteResult>;
  createEnvironment(input: DesktopApiEnvironmentInput): Promise<DesktopApiEnvironment>;
  updateEnvironment(
    id: string,
    input: DesktopApiEnvironmentUpdateInput,
  ): Promise<DesktopApiEnvironment>;
  deleteEnvironment(id: string, version?: number): Promise<DesktopApiDeleteResult>;
  send(input: DesktopApiSendInput): Promise<DesktopApiSendResult>;
  historyDetail(id: string): Promise<DesktopApiHistoryDetail>;
  clearHistory(): Promise<DesktopApiClearHistoryResult>;
  openStream(
    input: DesktopApiStreamTicketInput,
  ): Promise<{ socket: WebSocket | EventSource; resolvedUrl: string }>;
  importHttp(
    input: DesktopApiImportHttpInput & { grantToken?: string },
  ): Promise<DesktopApiCollection>;
  exportHttp(
    input: DesktopApiExportHttpInput & { grantToken?: string },
  ): Promise<DesktopApiExportHttpResult>;
}

export function createApiClientModuleApi(client: ApiClientDesktopClient): ApiClientModuleApi {
  async function call<T>(
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE" = "GET",
    body?: unknown,
    version?: number,
  ): Promise<T> {
    const response = await client.appBackend.request({
      method,
      path,
      body,
      headers: { "Accept-Language": locale.value },
      ...(version === undefined ? {} : { query: { version } }),
    });
    if (response.status < 200 || response.status >= 300) {
      let error: { code?: string; message?: string } = {};
      try {
        error = JSON.parse(response.bodyText);
      } catch {
        /* Gateway returned a non-JSON error. */
      }
      throw Object.assign(new Error(error?.message || `HTTP ${response.status}`), {
        status: response.status,
        code: error?.code,
      });
    }
    return JSON.parse(response.bodyText) as T;
  }
  return {
    workspace: () => call("/workspace"),
    createCollection: (input) => call("/collections", "POST", input),
    updateCollection: (id, input) => call(`/collections/${id}`, "PUT", input),
    deleteCollection: (id, version) => call(`/collections/${id}`, "DELETE", undefined, version),
    createRequest: (input) => call("/requests", "POST", input),
    updateRequest: (id, input) => call(`/requests/${id}`, "PUT", input),
    deleteRequest: (id, version) => call(`/requests/${id}`, "DELETE", undefined, version),
    createEnvironment: (input) => call("/environments", "POST", input),
    updateEnvironment: (id, input) => call(`/environments/${id}`, "PUT", input),
    deleteEnvironment: (id, version) => call(`/environments/${id}`, "DELETE", undefined, version),
    send: (input) => call("/send", "POST", input),
    historyDetail: (id) => call(`/history/${id}`),
    clearHistory: () => call("/history", "DELETE"),
    async openStream(input) {
      const { token, resolvedUrl } = await call<{ token: string; resolvedUrl: string }>(
        "/streams",
        "POST",
        input,
      );
      const path = `/streams/${input.mode}/${encodeURIComponent(token)}`;
      const socket =
        input.mode === "sse"
          ? await client.appBackend.openEventStream(path)
          : await client.appBackend.openWebSocket(path);
      return { socket, resolvedUrl };
    },
    importHttp: (input) => call("/import", "POST", input),
    exportHttp: (input) => call("/export", "POST", input),
  };
}
