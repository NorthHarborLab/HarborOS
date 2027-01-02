import { parse, type ParseError } from "jsonc-parser";
import { object, parent, within } from "./projectConfig";
import {
  projectFiles,
  type ProjectBuffer,
  type ProjectFileLimits,
  type ProjectReader,
} from "./projectFiles";
import type { PythonImports } from "./pythonImports";

export const pythonFile = (path: string) =>
  /\.pyi?$/i.test(path) &&
  !path
    .split("/")
    .some((part) => ["node_modules", "__pycache__", "site-packages", "venv"].includes(part));

function modulePath(from: string, name: string) {
  const dots = name.match(/^\.+/)?.[0].length ?? 0;
  const rest = name.slice(dots);
  if (!rest && !dots) return;
  if (
    rest &&
    !/^[\p{ID_Start}_][\p{ID_Continue}]*(\.[\p{ID_Start}_][\p{ID_Continue}]*)*$/u.test(rest)
  )
    return;
  let folder = parent(from);
  for (let i = 1; i < dots; i++) {
    if (!folder) return;
    folder = parent(folder);
  }
  return { relative: !!dots, folder, parts: rest ? rest.split(".") : [] };
}

export async function loadPythonSources(
  api: ProjectReader,
  entry: ProjectBuffer,
  tabs: readonly ProjectBuffer[],
  alive: () => boolean,
  inspect: (text: string) => Promise<PythonImports>,
  first: PythonImports,
  limits?: ProjectFileLimits,
) {
  const path = entry.relativePath;
  const files = projectFiles(
    api,
    entry,
    tabs,
    alive,
    (name) =>
      pythonFile(name) || name === "pyrightconfig.json" || name.endsWith("/pyrightconfig.json"),
    false,
    limits,
  );
  if (
    !entry.rootPath ||
    !pythonFile(path) ||
    within("", path) !== path ||
    (await files.read(path)) === undefined
  )
    throw new Error("请选择工作区内不超过 256 KiB 的 Python 文件");
  let folder = parent(path),
    partial = false,
    mode = "basic",
    config = "";
  const extra = new Set<string>();
  for (;;) {
    const file = within(folder, "pyrightconfig.json");
    const text = file && (await files.read(file));
    if (text !== undefined && file) {
      config = file;
      const errors: ParseError[] = [];
      const settings: unknown = parse(text, errors, { allowTrailingComma: true });
      if (!errors.length && object(settings)) {
        if (settings.typeCheckingMode === "strict" || settings.typeCheckingMode === "basic")
          mode = settings.typeCheckingMode;
        else if (settings.typeCheckingMode !== undefined) partial = true;
        if (Array.isArray(settings.extraPaths)) {
          for (const name of settings.extraPaths.slice(0, 8)) {
            const resolved = typeof name === "string" && name ? within(folder, name) : undefined;
            if (
              resolved !== undefined &&
              pythonFile(resolved ? resolved + "/__init__.py" : "__init__.py")
            )
              extra.add(resolved);
            else partial = true;
          }
          if (settings.extraPaths.length > 8) partial = true;
        }
        if (settings.extends || settings.executionEnvironments) partial = true;
      } else partial = true;
      break;
    }
    if (!folder) break;
    folder = parent(folder);
  }
  const roots = new Set([folder, ...extra]);
  const src = within(folder, "src");
  if (src) roots.add(src);
  roots.add("");
  if (!config) roots.add(parent(path));
  const queued = new Map([[path, entry.content]]);
  async function include(candidate: string) {
    const text = await files.read(candidate);
    if (text === undefined) return false;
    queued.set(candidate, text);
    return true;
  }
  async function resolve(root: string, parts: string[]) {
    let dir = root;
    if (!parts.length && dir)
      return (await include(dir + "/__init__.pyi")) || (await include(dir + "/__init__.py"));
    for (const [i, part] of parts.entries()) {
      const stem = within(dir, part);
      if (!stem || !pythonFile(stem + "/__init__.py")) return false;
      const isDirectory = (await files.find(stem))?.kind === "directory";
      if (isDirectory) {
        const init =
          (await include(stem + "/__init__.pyi")) || (await include(stem + "/__init__.py"));
        if (init) {
          if (i === parts.length - 1) return true;
          dir = stem;
          continue;
        }
      }
      if ((await include(stem + ".pyi")) || (await include(stem + ".py"))) return true;
      if (!isDirectory) return false;
      dir = stem;
    }
    return false;
  }
  let links = 0;
  outer: for (const [from, content] of queued) {
    files.check();
    const imports = from === path ? first : await inspect(content);
    partial ||= imports.partial;
    for (const name of imports.modules) {
      files.check();
      if (++links > 10_000 || files.full) {
        partial = true;
        break outer;
      }
      const request = modulePath(from, name);
      if (!request) {
        partial = true;
        continue;
      }
      for (const base of request.relative ? [request.folder] : roots) {
        if (await resolve(base, request.parts)) break;
      }
    }
  }
  files.check();
  return {
    sources: queued,
    extraPaths: [...roots].filter(Boolean),
    config,
    mode,
    bytes: files.bytes,
    limited: files.limited,
    partial,
  };
}
export type PythonProject = Awaited<ReturnType<typeof loadPythonSources>>;
