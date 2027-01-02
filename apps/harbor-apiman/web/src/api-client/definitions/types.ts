import type {
  DesktopAppBackend,
  DesktopApiAuthType,
  DesktopApiBodyMode,
  DesktopApiClearHistoryResult,
  DesktopApiCollection,
  DesktopApiCollectionInput,
  DesktopApiCollectionUpdateInput,
  DesktopApiDeleteResult,
  DesktopApiEnvironment,
  DesktopApiEnvironmentInput,
  DesktopApiEnvironmentUpdateInput,
  DesktopApiEnvironmentVariable,
  DesktopApiExportHttpInput,
  DesktopApiExportHttpResult,
  DesktopApiHeader,
  DesktopApiHistoryDetail,
  DesktopApiHistoryRequest,
  DesktopApiHistorySummary,
  DesktopApiImportHttpInput,
  DesktopApiKeyValue,
  DesktopApiRequest,
  DesktopApiRequestDefinition,
  DesktopApiRequestInput,
  DesktopApiRequestUpdateInput,
  DesktopApiSendInput,
  DesktopApiSendResult,
  DesktopApiStreamClientMessage,
  DesktopApiStreamFrame,
  DesktopApiStreamMode,
  DesktopApiStreamTicketInput,
  DesktopApiTimings,
  DesktopApiWorkspace,
} from "@mistyberry/desktop-sdk/contracts";
import type { RequestSubTab, ResponseViewTab } from "./constants";

export type {
  DesktopApiAuthType,
  DesktopApiBodyMode,
  DesktopApiClearHistoryResult,
  DesktopApiCollection,
  DesktopApiCollectionInput,
  DesktopApiCollectionUpdateInput,
  DesktopApiDeleteResult,
  DesktopApiEnvironment,
  DesktopApiEnvironmentInput,
  DesktopApiEnvironmentUpdateInput,
  DesktopApiEnvironmentVariable,
  DesktopApiExportHttpInput,
  DesktopApiExportHttpResult,
  DesktopApiHeader,
  DesktopApiHistoryDetail,
  DesktopApiHistoryRequest,
  DesktopApiHistorySummary,
  DesktopApiImportHttpInput,
  DesktopApiKeyValue,
  DesktopApiRequest,
  DesktopApiRequestDefinition,
  DesktopApiRequestInput,
  DesktopApiRequestUpdateInput,
  DesktopApiSendInput,
  DesktopApiSendResult,
  DesktopApiStreamClientMessage,
  DesktopApiStreamFrame,
  DesktopApiStreamMode,
  DesktopApiStreamTicketInput,
  DesktopApiTimings,
  DesktopApiWorkspace,
};

export type ApiClientDesktopClient = {
  appBackend: Pick<DesktopAppBackend, "request" | "openEventStream" | "openWebSocket">;
};

export type SidebarTabKind = "collections" | "history";

export type SemanticTone = "accent" | "success" | "info" | "warning" | "danger" | "neutral";

export interface PlaceholderTokenOption {
  token: string;
  label: string;
  kind: "env" | "secret";
  detail: string;
}

export interface HttpWorkspaceTab {
  kind: "http";
  id: string;
  title: string;
  savedRequestId: string | null;
  savedCollectionId: string | null;
  savedSortOrder: number;
  savedVersion: number | null;
  dirty: boolean;
  method: string;
  url: string;
  queryParams: DesktopApiKeyValue[];
  headers: DesktopApiKeyValue[];
  bodyMode: DesktopApiBodyMode;
  bodyText: string;
  formFields: DesktopApiKeyValue[];
  authType: DesktopApiAuthType;
  authToken: string;
  authUsername: string;
  authPassword: string;
  authHeaderName: string;
  followRedirects: boolean;
  verifyTls: boolean;
  timeoutSeconds: number;
  activeSubTab: RequestSubTab;
  responseViewTab: ResponseViewTab;
  sending: boolean;
  response: DesktopApiSendResult | null;
  lastError: string | null;
}

export type StreamConnectionState = "disconnected" | "connecting" | "connected" | "error";

export type StreamMessageFormat = "text" | "json";

export interface StreamTimelineItem {
  id: string;
  direction: "server" | "client";
  frameType: DesktopApiStreamFrame["type"] | "client-send";
  timestamp: string;
  eventName?: string;
  eventId?: string;
  data?: string;
  isBinary?: boolean;
  statusCode?: number;
  badgeLabel: string;
  tone: SemanticTone;
}

export interface StreamWorkspaceTab {
  kind: "stream";
  id: string;
  title: string;
  streamMode: DesktopApiStreamMode;
  url: string;
  headers: DesktopApiKeyValue[];
  subprotocolsText: string;
  verifyTls: boolean;
  connectionState: StreamConnectionState;
  resolvedUrl: string | null;
  frames: StreamTimelineItem[];
  messageDraft: string;
  messageFormat: StreamMessageFormat;
  lastError: string | null;
}

export type WorkspaceTab = HttpWorkspaceTab | StreamWorkspaceTab;

export interface IncomingDebugEndpointIntent {
  kind: "debug-http-endpoint";
  baseUrl: string;
}
