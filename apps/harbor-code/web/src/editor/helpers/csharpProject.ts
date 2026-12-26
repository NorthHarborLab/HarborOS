import { baseParse, NodeTypes, type ElementNode } from "@vue/compiler-dom";
import { parent, within } from "./projectConfig";
import {
  projectFiles,
  type ProjectBuffer,
  type ProjectFileLimits,
  type ProjectReader,
} from "./projectFiles";

interface Unit {
  files: { path: string; text: string }[];
  references: number[];
  symbols: string[];
  implicitUsings: boolean;
  nullable: boolean;
}

function attribute(node: ElementNode, name: string) {
  for (const prop of node.props)
    if (prop.type === NodeTypes.ATTRIBUTE && prop.name === name) return prop.value?.content;
}

// 只读取项目顶层的字面声明。拒绝 DTD 和实体，不求值属性、条件、导入或任务。
function settings(xml: string, inherited?: string) {
  const options = {
    partial: false,
    references: new Set<string>(),
    symbols: new Set<string>(),
    implicitUsings: false,
    nullable: false,
    remove: new Set<string>(),
    skip: new Set<string>(),
  };
  function parse(source: string, props: boolean) {
    try {
      if (/<!DOCTYPE|<!ENTITY/i.test(source)) throw Error();
      const document = baseParse(source.replace(/^\s*<\?xml[^?]*\?>/, ""), {
        parseMode: "base",
        comments: false,
      });
      const root = document.children.find((n) => n.type === NodeTypes.ELEMENT);
      if (!root || root.tag !== "Project") throw Error();
      if (!props && attribute(root, "Sdk") !== "Microsoft.NET.Sdk") options.partial = true;
      for (const group of root.children) {
        if (group.type !== NodeTypes.ELEMENT) continue;
        if (props && group.tag !== "PropertyGroup") continue;
        if (group.props.length || !["PropertyGroup", "ItemGroup"].includes(group.tag)) {
          options.partial = true;
          continue;
        }
        for (const field of group.children) {
          if (field.type !== NodeTypes.ELEMENT) continue;
          if (attribute(field, "Condition") !== undefined) {
            options.partial = true;
            continue;
          }
          const child = field.children[0];
          const value = child?.type === NodeTypes.TEXT ? child.content.trim() : "";
          if (group.tag === "PropertyGroup") {
            if (props && !["ImplicitUsings", "Nullable", "DefineConstants"].includes(field.tag))
              continue;
            switch (field.tag) {
              case "ImplicitUsings":
              case "Nullable": {
                const flag = value.toLowerCase();
                if (!["enable", "disable", "true", "false"].includes(flag)) options.partial = true;
                const on = ["enable", "true"].includes(flag);
                if (field.tag === "Nullable") options.nullable = on;
                else options.implicitUsings = on;
                break;
              }
              case "DefineConstants":
                for (const symbol of value.split(/[;,\s]+/).filter(Boolean)) {
                  if (symbol === "$(DefineConstants)") continue;
                  if (
                    /^[A-Za-z_]\w{0,127}$/.test(symbol) &&
                    symbol !== "true" &&
                    symbol !== "false" &&
                    options.symbols.size < 1024
                  )
                    options.symbols.add(symbol);
                  else options.partial = true;
                }
                break;
              case "TargetFramework":
                if (!/^net(?:8|9|10|11)\.0$/i.test(value)) options.partial = true;
                break;
              case "OutputType":
              case "RootNamespace":
              case "AssemblyName":
                break;
              default:
                options.partial = true;
            }
          } else if (field.tag === "ProjectReference") {
            const include = attribute(field, "Include")?.replaceAll("\\", "/");
            if (
              include &&
              !/[$@*;<>|]/.test(include) &&
              /\.csproj$/i.test(include) &&
              field.props.length === 1 &&
              !field.children.length &&
              options.references.size < 256
            )
              options.references.add(include);
            else options.partial = true;
          } else if (field.tag === "Compile" && attribute(field, "Remove")) {
            for (const path of attribute(field, "Remove")!.replaceAll("\\", "/").split(";")) {
              const dir = path.match(/^([^*]+)\/\*\*(?:\/\*(?:\.cs)?)?$/)?.[1];
              if (dir) options.skip.add(dir);
              else if (!/[$@*?]/.test(path)) options.remove.add(path);
              else options.partial = true;
            }
          } else options.partial = true;
        }
      }
    } catch {
      options.partial = true;
    }
  }
  if (inherited !== undefined) parse(inherited, true);
  parse(xml, false);
  return options;
}

const excluded = /^(bin|obj|node_modules|packages|dist|out)$/i;
const isSource = (path: string) => /\.cs$/i.test(path);
const isProject = (path: string) => /\.csproj$/i.test(path);
export async function loadCSharpProject(
  api: ProjectReader,
  entry: ProjectBuffer,
  tabs: readonly ProjectBuffer[],
  alive: () => boolean,
  limits?: ProjectFileLimits,
) {
  const store = projectFiles(
    api,
    entry,
    tabs,
    alive,
    (p) => isSource(p) || isProject(p) || /(?:^|\/)Directory\.Build\.props$/.test(p),
    false,
    limits,
  );
  const path = entry.relativePath;
  if (!isSource(path) || (await store.read(path)) === undefined)
    throw Error("当前文件超出 C# 分析范围");
  const sources = new Map([[path, entry.content]]);
  const projects: Unit[] = [];
  const known = new Map<string, number>();
  let partial = false;
  async function children(dir: string) {
    const listing = await store.list(dir);
    if (!listing) partial = true;
    return listing ? [...listing.values()] : [];
  }
  let config = "";
  for (let dir = parent(path); ; dir = parent(dir)) {
    const matches = (await children(dir)).filter(
      (row) => row.kind === "file" && isProject(row.name),
    );
    if (matches.length) {
      if (matches.length === 1) config = matches[0]!.relativePath;
      else partial = true;
      break;
    }
    if (!dir) break;
  }
  // MSBuild 默认只导入项目所在目录向上遇到的第一个 Directory.Build.props。
  async function buildProps(dir: string) {
    for (let current = dir; ; current = parent(current)) {
      const candidate = (current ? current + "/" : "") + "Directory.Build.props";
      if ((await store.find(candidate))?.kind === "file") {
        const contents = await store.read(candidate);
        if (contents === undefined) partial = true;
        return contents;
      }
      if (!current) return;
    }
  }
  async function collect(file: string, main = false): Promise<number> {
    const index = known.get(file);
    if (index !== undefined) return index;
    if (known.size >= 256) return -1;
    known.set(file, -1);
    const dir = file ? parent(file) : parent(path);
    const xml = file ? await store.read(file) : undefined;
    if (!main && xml === undefined) return -1;
    const opts = settings(xml ?? "", file ? await buildProps(dir) : undefined);
    partial ||= opts.partial;
    const unit: Unit = {
      files: main ? [{ path, text: entry.content }] : [],
      references: [],
      symbols: [...opts.symbols],
      implicitUsings: opts.implicitUsings,
      nullable: opts.nullable,
    };
    const queue = [dir];
    while (queue.length && !store.full) {
      const current = queue.shift()!;
      const rows = await children(current);
      if (current !== dir && rows.some((row) => isProject(row.name))) continue;
      for (const row of rows) {
        const target = row.relativePath;
        const local = dir ? target.slice(dir.length + 1) : target;
        if (row.kind === "directory" && file && !excluded.test(row.name) && !opts.skip.has(local))
          queue.push(target);
        if (row.kind !== "file" || !isSource(target) || target === path || opts.remove.has(local))
          continue;
        if (sources.has(target)) {
          partial = true;
          continue;
        }
        const text = await store.read(target);
        if (text === undefined) {
          partial = true;
          continue;
        }
        sources.set(target, text);
        unit.files.push({ path: target, text });
      }
    }
    for (const request of opts.references) {
      const target = within(dir, request);
      const dep =
        target && !target.split("/").some((name) => excluded.test(name))
          ? await collect(target)
          : -1;
      if (dep === -1) partial = true;
      else if (!unit.references.includes(dep)) unit.references.push(dep);
    }
    const id = projects.push(unit) - 1;
    known.set(file, id);
    return id;
  }
  await collect(config, true);
  store.check();
  return { config, projects, sources, partial, limited: store.limited, bytes: store.bytes };
}
