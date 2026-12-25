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

/** 面向全栈 .hpkg 前端的受控后端调用桥。 */
export interface DesktopAppBackend {
  request(input: DesktopAppBackendRequest): Promise<DesktopAppBackendResponse>;
}

export type DesktopAppBackendMethod = "appBackend.request";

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
