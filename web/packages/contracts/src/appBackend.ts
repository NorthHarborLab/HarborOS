/** 描述已安装全栈 .mbpkg 软件访问自身按需唤醒后端进程的查询参数字典。 */
export type DesktopAppBackendQuery = Record<string, string | number | boolean | null | undefined>;

/** 描述跨窗口桥接传输的后端请求参数（不含不可克隆的 AbortSignal）。 */
export interface DesktopAppBackendWireRequest {
  method?: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  path: string;
  query?: DesktopAppBackendQuery;
  headers?: Record<string, string>;
  body?: unknown;
  timeoutMs?: number;
  responseType?: "text" | "bytes";
}

/** 描述已安装全栈 .mbpkg 软件访问自身按需唤醒后端进程的客户端请求参数。 */
export interface DesktopAppBackendRequest extends DesktopAppBackendWireRequest {
  signal?: AbortSignal;
}

/** 描述宿主侧返回的已安装全栈 .mbpkg 软件后端响应信封。 */
export interface DesktopAppBackendResponse {
  status: number;
  headers: Record<string, string>;
  bodyText: string;
  bodyBytes?: Uint8Array;
}

/** 描述客户端侧包装后的后端响应对象，支持 JSON 与字节读取。 */
export interface DesktopAppBackendClientResponse extends DesktopAppBackendResponse {
  json<T = unknown>(): T;
  bytes(): Uint8Array;
}

/** 描述 JSON 快捷请求的可选参数。 */
export interface DesktopAppBackendJsonOptions {
  query?: DesktopAppBackendQuery;
  headers?: Record<string, string>;
  timeoutMs?: number;
  signal?: AbortSignal;
}

/** 描述字节流快捷请求的可选参数。 */
export interface DesktopAppBackendBytesOptions extends DesktopAppBackendJsonOptions {
  method?: DesktopAppBackendWireRequest["method"];
  body?: unknown;
}

/** 描述单帧标准 SSE 消息。 */
export interface DesktopSseMessage<T = string> {
  event: string;
  data: T;
  rawData: string;
  id?: string;
  retry?: number;
}

/** 描述基于短期直连票据与 fetch 逐帧解析的 SSE 流请求参数（支持 GET 与 POST）。 */
export interface DesktopAppBackendSseOptions<T = string> {
  method?: "GET" | "POST";
  query?: DesktopAppBackendQuery;
  headers?: Record<string, string>;
  body?: unknown;
  timeoutMs?: number;
  signal?: AbortSignal;
  parseJson?: boolean;
  parse?: (rawData: string, event: string) => T;
}

/** 由桌面为当前软件的后端路径签发短期直连票据。 */
export type DesktopAppBackendStreamTicketRequest = Pick<
  DesktopAppBackendWireRequest,
  "path" | "query"
>;

export interface DesktopAppBackendStreamTicketResponse {
  ticket: string;
  directUrl: string;
  wsUrl: string;
  expiresAtMs: number;
}

/** 宿主侧 appBackend 桥接实现契约。 */
export interface DesktopAppBackendHost {
  request(input: DesktopAppBackendWireRequest): Promise<DesktopAppBackendResponse>;
  createStreamTicket?(
    input: DesktopAppBackendStreamTicketRequest,
  ): Promise<DesktopAppBackendStreamTicketResponse>;
}

/** 面向全栈 .mbpkg 前端的受控后端调用桥。 */
export interface DesktopAppBackend {
  request(input: DesktopAppBackendRequest): Promise<DesktopAppBackendClientResponse>;
  requestBytes(
    pathOrInput: string | DesktopAppBackendRequest,
    options?: DesktopAppBackendBytesOptions,
  ): Promise<Uint8Array>;
  getJson<T = unknown>(path: string, options?: DesktopAppBackendJsonOptions): Promise<T>;
  postJson<T = unknown>(
    path: string,
    body?: unknown,
    options?: DesktopAppBackendJsonOptions,
  ): Promise<T>;
  putJson<T = unknown>(
    path: string,
    body?: unknown,
    options?: DesktopAppBackendJsonOptions,
  ): Promise<T>;
  deleteJson<T = unknown>(
    path: string,
    options?: DesktopAppBackendJsonOptions & { body?: unknown },
  ): Promise<T>;
  streamSse<T = string>(
    path: string,
    options?: DesktopAppBackendSseOptions<T>,
  ): AsyncGenerator<DesktopSseMessage<T>, void, void>;
  createStreamTicket(
    input: DesktopAppBackendStreamTicketRequest,
  ): Promise<DesktopAppBackendStreamTicketResponse>;
  resolveDirectUrl(input: DesktopAppBackendStreamTicketRequest): Promise<string>;
  openWebSocket(
    path: string,
    options?: { query?: DesktopAppBackendQuery; protocols?: string | string[] },
  ): Promise<WebSocket>;
  openEventStream(
    path: string,
    options?: { query?: DesktopAppBackendQuery },
  ): Promise<EventSource>;
}

export type DesktopAppBackendMethod = "appBackend.request" | "appBackend.createStreamTicket";

/** 系统文件选择器的起始位置与文件类型筛选。 */
export interface DesktopFileDialogOptions {
  /** 选择目录时单独确认三十天只读后台元数据索引授权 */
  backgroundIndex?: boolean;
  title?: string;
  initialPath?: string;
  accept?: string[];
}

export interface DesktopSaveFileDialogOptions extends DesktopFileDialogOptions {
  suggestedName?: string;
}

export interface DesktopFileDialogResultItem {
  path: string;
  name: string;
  isDirectory: boolean;
  sizeBytes: number;
  grantToken: string;
}

export interface DesktopSecretPickerOptions {
  title?: string;
  category?: string;
  allowCreate?: boolean;
}

export interface DesktopPickedSecret {
  secretKey: string;
  name: string;
  category: string;
}

/** 取消单选或保存时返回 null，取消多选时返回空数组。 */
export interface DesktopDialogs {
  openFile(options?: DesktopFileDialogOptions): Promise<DesktopFileDialogResultItem | null>;
  openFiles(options?: DesktopFileDialogOptions): Promise<DesktopFileDialogResultItem[]>;
  selectDirectory(options?: DesktopFileDialogOptions): Promise<DesktopFileDialogResultItem | null>;
  saveFile(options?: DesktopSaveFileDialogOptions): Promise<DesktopFileDialogResultItem | null>;
  pickSecret?(options?: DesktopSecretPickerOptions): Promise<DesktopPickedSecret | null>;
}

export type DesktopDialogsMethod = `dialogs.${keyof DesktopDialogs}`;

export interface DesktopClipboard {
  readText(): Promise<string>;
  writeText(text: string): Promise<void>;
}

export type DesktopClipboardMethod = `clipboard.${keyof DesktopClipboard}`;

/** appId 指定目标应用，payload 由收发双方约定。 */
export interface DesktopAppIntentEnvelope {
  appId: string;
  intent: string;
  payload?: unknown;
}

/** 描述软件清单声明的跨应用意图能力。 */
export interface DesktopAppIntentDefinition {
  id: string;
  name: string;
  description?: string;
}

/** 描述软件清单声明的静态桌面命令面板条目。 */
export interface DesktopAppCommandDefinition {
  id: string;
  title: string;
  keywords?: string[];
}

/** 描述经过桌面目录匹配后的已安装/已授权意图处理应用。 */
export interface DesktopMatchedIntentHandler {
  appId: string;
  appName: string;
  appIcon: string;
  intentId: string;
  intentName: string;
  description?: string;
  isPackage: boolean;
}

export interface DesktopIntents {
  list(intentId?: string): Promise<DesktopMatchedIntentHandler[]>;
  send(envelope: DesktopAppIntentEnvelope): Promise<void>;
  onReceive(listener: (envelope: DesktopAppIntentEnvelope) => void): () => void;
}

export type DesktopIntentsMethod = "intents.send" | "intents.list";

/** 描述软件向 MistyBerry File 注册的文件后缀或目录右键打开动作。 */
export interface DesktopFileHandlerDefinition {
  id: string;
  name: string;
  icon?: string;
  extensions?: string[];
  supportsDirectories?: boolean;
}

/** 描述经过桌面目录匹配后的可调用文件处理器项。 */
export interface DesktopMatchedFileHandler {
  appId: string;
  appName: string;
  appIcon: string;
  handlerId: string;
  handlerName: string;
  icon: string;
  isPackage: boolean;
}

/** 描述跨应用派发的文件/目录打开方式意图。 */
export interface DesktopOpenWithRequest {
  appId: string;
  handlerId: string;
  path: string;
  isDirectory?: boolean;
}

/** 面向 MistyBerry File 及桌面应用的文件关联查询与打开桥。 */
export interface DesktopFileHandlers {
  list(query: { extension?: string; isDirectory?: boolean }): Promise<DesktopMatchedFileHandler[]>;
  openWith(input: DesktopOpenWithRequest): Promise<void>;
}

export type DesktopFileHandlersMethod = "fileHandlers.list" | "fileHandlers.openWith";
