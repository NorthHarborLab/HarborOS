import type { HarborFileHandlerDefinition } from "@harbor/app-sdk";

export interface MatchedFileHandler {
  readonly appId: string;
  readonly appName: string;
  readonly appIcon: string;
  readonly handler: HarborFileHandlerDefinition;
}

export interface FileHandlerCatalogSource {
  readonly id: string;
  readonly name: string;
  readonly icon: string;
  readonly fileHandlers?: readonly HarborFileHandlerDefinition[];
}

export function extractFileExtension(fileNameOrPath: string): string {
  const base = fileNameOrPath.split("/").pop() ?? fileNameOrPath;
  const dot = base.lastIndexOf(".");
  if (dot <= 0) {
    return "";
  }
  return base.slice(dot).toLowerCase();
}

/**
 * 根据目标文件扩展名或文件夹属性，动态匹配当前目录中所有注册了右键打开方式的 T0 工具与 .hpkg 软件包。
 */
export function matchFileHandlers(
  catalog: readonly FileHandlerCatalogSource[],
  fileNameOrPath: string,
  isDirectory: boolean,
): MatchedFileHandler[] {
  const ext = isDirectory ? "" : extractFileExtension(fileNameOrPath);
  const matches: MatchedFileHandler[] = [];

  for (const app of catalog) {
    const handlers = app.fileHandlers;
    if (!handlers || handlers.length === 0) {
      continue;
    }
    for (const handler of handlers) {
      if (isDirectory) {
        if (handler.supportsDirectories) {
          matches.push({ appId: app.id, appName: app.name, appIcon: app.icon, handler });
        }
        continue;
      }
      const exts = handler.extensions ?? [];
      if (exts.some((e) => e === "*" || (ext && e.toLowerCase() === ext))) {
        matches.push({ appId: app.id, appName: app.name, appIcon: app.icon, handler });
      }
    }
  }

  return matches;
}
