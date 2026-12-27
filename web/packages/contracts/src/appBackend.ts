/** 描述已安装全栈 .hpkg 软件访问自身按需唤醒后端进程的请求参数。 */
export interface DesktopAppBackendRequest {
  method?: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  path: string;
  query?: Record<string, string | number | boolean | null | undefined>;
  headers?: Record<string, string>;
  body?: unknown;
}

/** 描述已安装全栈 .hpkg 软件后端响应信封。 */
export interface DesktopAppBackendResponse {
  status: number;
  headers: Record<string, string>;
  bodyText: string;
}

/** 由桌面为当前软件的后端路径签发短期直连票据。 */
export type DesktopAppBackendStreamTicketRequest = Pick<DesktopAppBackendRequest, "path" | "query">;

export interface DesktopAppBackendStreamTicketResponse {
  ticket: string;
  directUrl: string;
  wsUrl: string;
  expiresAtMs: number;
}

/** 面向全栈 .hpkg 前端的受控后端调用桥。 */
export interface DesktopAppBackend {
  request(input: DesktopAppBackendRequest): Promise<DesktopAppBackendResponse>;
  createStreamTicket(
    input: DesktopAppBackendStreamTicketRequest,
  ): Promise<DesktopAppBackendStreamTicketResponse>;
  resolveDirectUrl(input: DesktopAppBackendStreamTicketRequest): Promise<string>;
  openWebSocket(
    path: string,
    options?: { query?: DesktopAppBackendRequest["query"]; protocols?: string | string[] },
  ): Promise<WebSocket>;
  openEventStream(
    path: string,
    options?: { query?: DesktopAppBackendRequest["query"] },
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

/** 描述软件向 Harbor File 注册的文件后缀或目录右键打开动作。 */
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

/** 面向 Harbor File 及桌面应用的文件关联查询与打开桥。 */
export interface DesktopFileHandlers {
  list(query: { extension?: string; isDirectory?: boolean }): Promise<DesktopMatchedFileHandler[]>;
  openWith(input: DesktopOpenWithRequest): Promise<void>;
}

export type DesktopFileHandlersMethod = "fileHandlers.list" | "fileHandlers.openWith";
