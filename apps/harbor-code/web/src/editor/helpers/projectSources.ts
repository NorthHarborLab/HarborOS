import {
  fileByteLimit,
  projectFiles,
  type ProjectBuffer,
  type ProjectFileLimits,
  type ProjectReader,
} from "./projectFiles";
export type { ProjectReader, ProjectBuffer } from "./projectFiles";
import { candidates, object, parent, readProjectOptions, within } from "./projectConfig";
import { projectImports } from "./projectImports";

const script = /\.[cm]?[jt]sx?$/i;
const declaration = /\.d\.[cm]?ts$/i;
const extensions = [".ts", ".tsx", ".d.ts", ".js", ".jsx", ".mts", ".cts", ".mjs", ".cjs"];

export async function loadProject(
  api: ProjectReader,
  entry: ProjectBuffer,
  tabs: readonly ProjectBuffer[],
  alive: () => boolean,
  limits?: ProjectFileLimits,
) {
  const { rootPath, relativePath } = entry;
  const files = projectFiles(
    api,
    entry,
    tabs,
    alive,
    (path) => {
      const vendor = path.split("/").includes("node_modules");
      if (vendor && !declaration.test(path) && !path.endsWith("/package.json")) return false;
      return script.test(path) || path.endsWith(".json") || path === relativePath;
    },
    true,
    limits,
  );
  const { read, find, texts, check } = files;
  const dependencies = new Map<string, string>();
  let partial = false,
    limited = false;
  async function moduleAt(base: string) {
    const stem = base.replace(/\.[cm]?jsx?$/, "");
    const choices = script.test(base)
      ? [...(stem === base ? [] : extensions.map((ext) => stem + ext)), base]
      : extensions.map((ext) => base + ext);
    for (const path of choices) if ((await read(path)) !== undefined) return path;
    if ((await find(base))?.kind !== "directory") return;
    const manifest = await read(base + "/package.json");
    if (manifest) {
      try {
        const pkg: unknown = JSON.parse(manifest);
        if (object(pkg)) {
          const types = pkg.types ?? pkg.typings;
          const path = typeof types === "string" ? within(base, types) : undefined;
          if (
            path?.startsWith(base + "/") &&
            declaration.test(path) &&
            (await read(path)) !== undefined
          )
            return path;
        }
      } catch (error) {
        if (!(error instanceof SyntaxError)) throw error;
        partial = true;
      }
    }
    for (const ext of extensions) {
      const path = base + "/index" + ext;
      if ((await read(path)) !== undefined) return path;
    }
  }
  if (
    !rootPath ||
    !relativePath ||
    within("", relativePath) !== relativePath ||
    (await read(relativePath)) === undefined
  )
    throw new Error("当前文件超出项目分析范围，请使用 256 KiB 以内的工作区脚本");
  const options = await readProjectOptions(relativePath, read, () => {
    partial = true;
  });
  async function resolve(from: string, name: string) {
    for (const path of candidates(from, name, options)) {
      const result = await moduleAt(path);
      if (result) return result;
    }
    if (
      !/^(@[\w-]+\/)?[\w-][\w.-]*(\/[\w-][\w.-]*)*$/.test(name) ||
      ["constructor", "prototype", "__proto__"].includes(name)
    )
      return;
    const types = name.replace(/^@([^/]+)\//, "$1__");
    for (let dir = parent(from); ; dir = parent(dir)) {
      if (!dir.endsWith("node_modules")) {
        for (const spec of [name, "@types/" + types]) {
          const path = within(dir, "node_modules/" + spec);
          if (!path) continue;
          const result = await moduleAt(path);
          if (result) {
            options.paths[name] = [result];
            return result;
          }
        }
      }
      if (!dir) return;
    }
  }
  const pending = [relativePath];
  let requests = 0;
  const missing = new Set<string>();
  for (const path of pending) {
    if (files.full) break;
    const imports = projectImports(path, texts.get(path)!);
    partial ||= imports.incomplete;
    for (const name of imports.names) {
      if (++requests > 10_000) {
        limited = true;
        break;
      }
      const result = await resolve(path, name);
      check();
      if (!result) {
        missing.add(name);
        continue;
      }
      if (result === relativePath || dependencies.has(result)) continue;
      dependencies.set(result, texts.get(result)!);
      pending.push(result);
    }
  }
  check();
  return {
    options,
    dependencies,
    missing: missing.size,
    limited: limited || files.limited,
    partial,
    bytes: files.bytes,
  };
}

export type ProjectAnalysis = Awaited<ReturnType<typeof loadProject>>;

export function importSignature(path: string, text: string) {
  if (text.length > fileByteLimit) throw new Error("当前文件超出项目分析上限");
  return JSON.stringify(projectImports(path, text));
}
