/** none | json | text | xml | form-urlencoded | multipart; unknown values are treated as text by the server. */
export type DesktopApiBodyMode = string;

/** none | bearer | basic | api-key (api-key sends authToken in authHeaderName). */
export type DesktopApiAuthType = string;

export type DesktopApiStreamMode = "sse" | "websocket";

export interface DesktopApiKeyValue {
  key: string;
  value: string;
  enabled: boolean;
}

export interface DesktopApiHeader {
  key: string;
  value: string;
}

export interface DesktopApiRequest {
  id: string;
  collectionId: string;
  name: string;
  method: string;
  url: string;
  queryParams: DesktopApiKeyValue[];
  headers: DesktopApiKeyValue[];
  bodyMode: DesktopApiBodyMode;
  bodyText: string | null;
  formFields: DesktopApiKeyValue[];
  authType: DesktopApiAuthType;
  authToken: string | null;
  authUsername: string | null;
  authPassword: string | null;
  authHeaderName: string | null;
  followRedirects: boolean;
  verifyTls: boolean;
  timeoutSeconds: number;
  sortOrder: number;
  version: number;
}

export interface DesktopApiCollection {
  id: string;
  name: string;
  description: string | null;
  sortOrder: number;
  version: number;
  requests: DesktopApiRequest[];
}

export interface DesktopApiEnvironmentVariable {
  key: string;
  value: string | null;
  secretReference: string | null;
  enabled: boolean;
}

export interface DesktopApiEnvironment {
  id: string;
  name: string;
  variables: DesktopApiEnvironmentVariable[];
  version: number;
}

export interface DesktopApiHistorySummary {
  id: string;
  method: string;
  resolvedUrl: string;
  statusCode: number | null;
  durationMs: number | null;
  responseSizeBytes: number | null;
  occurredAt: string;
}

export interface DesktopApiWorkspace {
  canExecute: boolean;
  canManage: boolean;
  secretReferences: string[];
  collections: DesktopApiCollection[];
  environments: DesktopApiEnvironment[];
  history: DesktopApiHistorySummary[];
}

export interface DesktopApiCollectionInput {
  name: string;
  description?: string | null;
  sortOrder?: number;
}

export interface DesktopApiCollectionUpdateInput extends DesktopApiCollectionInput {
  version: number;
}

/** Request definition fields shared by saved requests and ad-hoc sends. */
export interface DesktopApiRequestDefinition {
  method: string;
  url: string;
  queryParams?: DesktopApiKeyValue[];
  headers?: DesktopApiKeyValue[];
  bodyMode?: DesktopApiBodyMode;
  bodyText?: string | null;
  formFields?: DesktopApiKeyValue[];
  authType?: DesktopApiAuthType;
  authToken?: string | null;
  authUsername?: string | null;
  authPassword?: string | null;
  authHeaderName?: string | null;
  followRedirects?: boolean;
  verifyTls?: boolean;
  timeoutSeconds?: number;
}

export interface DesktopApiRequestInput extends DesktopApiRequestDefinition {
  collectionId: string;
  name: string;
  sortOrder?: number;
}

export interface DesktopApiRequestUpdateInput extends DesktopApiRequestInput {
  version: number;
}

export interface DesktopApiEnvironmentInput {
  name: string;
  variables?: DesktopApiEnvironmentVariable[];
}

export interface DesktopApiEnvironmentUpdateInput extends DesktopApiEnvironmentInput {
  version: number;
}

export interface DesktopApiDeleteResult {
  deleted: boolean;
}

export interface DesktopApiSendInput extends DesktopApiRequestDefinition {
  requestId?: string | null;
  environmentId?: string | null;
}

export interface DesktopApiTimings {
  connectMs: number | null;
  ttfbMs: number | null;
  totalMs: number;
}

export interface DesktopApiSendResult {
  historyId: string | null;
  resolvedUrl: string;
  statusCode: number;
  reasonPhrase: string | null;
  httpVersion: string | null;
  contentType: string | null;
  sizeBytes: number;
  truncated: boolean;
  isBinary: boolean;
  bodyText: string | null;
  bodyBase64: string | null;
  headers: DesktopApiHeader[];
  timings: DesktopApiTimings;
  curlPreview: string;
}

/** Masked snapshot of what was sent; secrets are rendered as "••••". */
export interface DesktopApiHistoryRequest extends DesktopApiSendInput {
  queryParams: DesktopApiKeyValue[];
  headers: DesktopApiKeyValue[];
  formFields: DesktopApiKeyValue[];
}

export interface DesktopApiHistoryDetail {
  id: string;
  request: DesktopApiHistoryRequest;
  response: DesktopApiSendResult | null;
  occurredAt: string;
}

export interface DesktopApiClearHistoryResult {
  cleared: boolean;
}

export interface DesktopApiStreamTicketInput {
  mode: DesktopApiStreamMode;
  environmentId?: string | null;
  url: string;
  headers?: DesktopApiKeyValue[];
  subprotocols?: string[];
  verifyTls?: boolean;
}

export interface DesktopApiStreamTicket {
  ticket: string;
  wsPath: string;
  /** Re-derived by the Shell from wsPath against its own origin; never trusted from the server. */
  wsUrl: string;
  mode: DesktopApiStreamMode;
  resolvedUrl: string;
  expiresAt: string;
}

/** Frames relayed over the stream WebSocket. */
export interface DesktopApiStreamFrame {
  type: "connected" | "sse-event" | "ws-message" | "error" | "closed";
  timestamp: string;
  eventName?: string;
  eventId?: string;
  data?: string;
  isBinary?: boolean;
  statusCode?: number;
}

/** Client-to-relay messages for websocket mode. */
export interface DesktopApiStreamClientMessage {
  type: "send" | "close";
  data?: string;
  isBinary?: boolean;
}

export interface DesktopApiImportHttpInput {
  collectionName?: string | null;
  content?: string | null;
  filePath?: string | null;
}

export interface DesktopApiExportHttpInput {
  collectionId: string;
  filePath?: string | null;
}

export interface DesktopApiExportHttpResult {
  collectionId: string;
  content: string;
  savedFilePath: string | null;
}

export interface DesktopDevApiClient {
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
  createStreamTicket(input: DesktopApiStreamTicketInput): Promise<DesktopApiStreamTicket>;
  importHttp(input: DesktopApiImportHttpInput): Promise<DesktopApiCollection>;
  exportHttp(input: DesktopApiExportHttpInput): Promise<DesktopApiExportHttpResult>;
}

export type DesktopDevApiClientMethod = `devApiClient.${keyof DesktopDevApiClient}`;
