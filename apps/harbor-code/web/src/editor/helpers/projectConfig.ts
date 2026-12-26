import { parse, type ParseError } from "jsonc-parser";

export function parent(path: string) {
  return path.slice(0, Math.max(0, path.lastIndexOf("/")));
}

// 所有候选都按工作区相对路径展开，不向文件接口传递原始导入或配置值。
export function within(directory: string, request: string): string | undefined {
  if (
    !request ||
    request.length > 1024 ||
    request.startsWith("/") ||
    /[\\:%?#\p{Cc}]/u.test(request)
  )
    return;
  const parts = directory ? directory.split("/") : [];
  for (const part of request.split("/")) {
    if (!part || part === ".") continue;
    if (part === "..") {
      if (!parts.length) return;
      parts.pop();
    } else {
      if (part.startsWith(".") || part.trim() !== part || parts.length >= 32) return;
      parts.push(part);
    }
  }
  const result = parts.join("/");
  return result.length <= 1024 ? result : undefined;
}

export function object(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

const flags = [
  "strict",
  "strictNullChecks",
  "noImplicitAny",
  "noImplicitThis",
  "alwaysStrict",
  "strictFunctionTypes",
  "strictPropertyInitialization",
  "noUnusedLocals",
  "noUnusedParameters",
  "noImplicitReturns",
  "noFallthroughCasesInSwitch",
  "esModuleInterop",
  "allowSyntheticDefaultImports",
  "experimentalDecorators",
  "checkJs",
  "noUncheckedIndexedAccess",
  "exactOptionalPropertyTypes",
  "allowImportingTsExtensions",
] as const;
export interface ProjectOptions {
  config?: string;
  base?: string;
  paths: Record<string, string[]>;
  flags: Partial<Record<(typeof flags)[number], boolean>>;
}

export async function readProjectOptions(
  entry: string,
  read: (path: string) => Promise<string | undefined>,
  partial: () => void,
): Promise<ProjectOptions> {
  const result: ProjectOptions = { paths: {}, flags: {} };
  const seen = new Set<string>();
  async function apply(path: string, text: string) {
    if (seen.has(path) || seen.size >= 6) throw new Error("项目配置循环引用或超过六层");
    seen.add(path);
    const errors: ParseError[] = [];
    const config: unknown = parse(text.replace(/^\uFEFF/, ""), errors, {
      allowTrailingComma: true,
    });
    if (errors.length || !object(config)) throw new Error("项目配置不是有效的 JSONC");
    const directory = parent(path);
    if (config.extends !== undefined) {
      for (const ref of Array.isArray(config.extends) ? config.extends : [config.extends]) {
        if (typeof ref !== "string" || !ref.startsWith(".")) {
          partial();
          continue;
        }
        const next = within(directory, ref.endsWith(".json") ? ref : ref + ".json");
        const content = next ? await read(next) : undefined;
        if (!next || content === undefined) {
          partial();
          continue;
        }
        await apply(next, content);
      }
    }
    const options = config.compilerOptions;
    if (!object(options)) return;
    for (const flag of flags) {
      const value = options[flag];
      if (typeof value === "boolean") result.flags[flag] = value;
    }
    if (typeof options.baseUrl === "string") {
      result.base = within(directory, options.baseUrl);
      if (result.base === undefined) throw new Error("项目配置的 baseUrl 不在可分析范围内");
    }
    if (object(options.paths)) {
      result.paths = {};
      for (const [pattern, targets] of Object.entries(options.paths)) {
        if (
          !pattern ||
          pattern.length > 256 ||
          pattern.split("*").length > 2 ||
          !Array.isArray(targets) ||
          ["__proto__", "constructor", "prototype"].includes(pattern) ||
          Object.keys(result.paths).length >= 64
        ) {
          partial();
          continue;
        }
        const paths: string[] = [];
        for (const target of targets) {
          const resolved =
            typeof target === "string" ? within(result.base ?? directory, target) : undefined;
          if (!resolved || paths.length >= 8 || resolved.split("*").length > 2) {
            partial();
            continue;
          }
          paths.push(resolved);
        }
        if (paths.length) result.paths[pattern] = paths;
      }
    }
  }
  for (let dir = parent(entry); ; dir = parent(dir)) {
    for (const name of ["tsconfig.json", "jsconfig.json"]) {
      const path = dir ? dir + "/" + name : name;
      const text = await read(path);
      if (text !== undefined) {
        await apply(path, text);
        result.config = path;
        return result;
      }
    }
    if (!dir) return result;
  }
}

export function candidates(from: string, request: string, options: ProjectOptions) {
  const paths: string[] = [];
  function append(dir: string, value: string) {
    const path = within(dir, value);
    if (path) paths.push(path);
  }
  if (request.startsWith(".")) append(parent(from), request);
  else {
    const match = Object.keys(options.paths)
      .filter((pattern) => {
        const [start, end] = pattern.split("*");
        return end === undefined
          ? pattern === request
          : request.startsWith(start!) &&
              request.endsWith(end) &&
              request.length >= start!.length + end.length;
      })
      .sort((a, b) => b.split("*")[0]!.length - a.split("*")[0]!.length)[0];
    if (match) {
      const [start, end] = match.split("*");
      const value = request.slice(start!.length, request.length - (end?.length ?? 0));
      for (const target of options.paths[match]!)
        append(
          "",
          target.replace("*", () => value),
        );
    }
    if (options.base !== undefined) append(options.base, request);
  }
  return paths;
}
