import { strFromU8, unzipSync } from "fflate";
import { parse, type ParseError } from "jsonc-parser";
import { object, parent, within } from "../helpers/projectConfig";
import { archiveLimit } from "./registry";
import { capabilities } from "./types";
import type { DebuggerContribution, Extension, Icons, Theme } from "./types";

const text = (v: unknown) => (typeof v === "string" ? v : "");
const strings = (v: unknown) =>
  Array.isArray(v) ? v.filter((s): s is string => typeof s === "string") : [];
const objects = (v: unknown) => (Array.isArray(v) ? v.filter(object) : []);
function dictionary(v: unknown) {
  return Object.fromEntries(
    Object.entries(object(v) ? v : {}).filter(
      (p): p is [string, string] => typeof p[1] === "string",
    ),
  );
}
function pair(v: unknown): [string, string] | undefined {
  if (Array.isArray(v) && v.length === 2 && typeof v[0] === "string" && typeof v[1] === "string")
    return [v[0], v[1]];
}
function json(source: string) {
  const errors: ParseError[] = [];
  const data: unknown = parse(source, errors, { allowTrailingComma: true });
  if (!object(data) || errors.length) throw Error("扩展中的 JSON 文件格式无效");
  return data;
}
function theme(data: Record<string, unknown>, label: string, dark: boolean): Theme {
  const valid = (s: string) => /^#(?:[0-9a-f]{6}|[0-9a-f]{8})$/i.test(s);
  const colors = Object.fromEntries(
    Object.entries(dictionary(data.colors)).filter(
      ([name, value]) => /^editor[\w]*\.[\w.]+$/.test(name) && valid(value),
    ),
  );
  const rules: Theme["rules"] = [];
  for (const rule of objects(data.tokenColors)) {
    if (!object(rule.settings)) continue;
    const foreground = text(rule.settings.foreground);
    if (!valid(foreground)) continue;
    for (const item of [...strings(rule.scope), text(rule.scope)]) {
      for (const token of item.split(",")) {
        if (/^[\w.-]+$/.test(token.trim()))
          rules.push({ token: token.trim(), foreground: foreground.slice(1, 7) });
      }
    }
  }
  return { label, dark, colors, rules };
}
export function parseVsix(bytes: Uint8Array, expected?: string): Extension {
  if (bytes.byteLength > archiveLimit) throw Error("扩展包超过 48 MiB");
  let count = 0,
    total = 0;
  const seen = new Set<string>();
  // 仅读取扩展目录下的声明和 SVG 图标。不解压可执行文件，不在磁盘创建文件。
  const files = unzipSync(bytes, {
    filter: ({ name, originalSize }) => {
      if (++count > 12000) throw Error("扩展包含过多文件");
      if (
        !name.startsWith("extension/") ||
        !/\.(?:jsonc?|tmLanguage|plist|code-snippets|svg)$/i.test(name)
      )
        return false;
      if (seen.has(name) || within("", name) !== name) throw Error("扩展包含重复或非法路径");
      seen.add(name);
      if (originalSize > 5 * 1024 * 1024 || (total += originalSize) > 22 * 1024 * 1024)
        throw Error("扩展声明资源过大");
      return true;
    },
  });
  function read(file: string, dir = "") {
    const name = within(dir, file);
    if (!name) throw Error("无效的扩展资源路径");
    const raw = files["extension/" + name];
    return raw ? strFromU8(raw).replace(/^\uFEFF/, "") : "";
  }
  const manifest = json(read("package.json"));
  const id = (text(manifest.publisher) + "." + text(manifest.name)).toLowerCase();
  if (
    !/^[a-z0-9_-]+\.[a-z0-9_-]+$/.test(id) ||
    !text(manifest.version) ||
    (expected && id !== expected.toLowerCase())
  )
    throw Error("扩展标识或版本无效");
  const c = object(manifest.contributes) ? manifest.contributes : {};
  // 只保留展示所需的声明。program 和 runtime 不参与路径解析，也不加载或执行。
  const debuggers: DebuggerContribution[] = [];
  const validId = /^[\w.+-]{1,80}$/;
  const metadata = (value: unknown) => {
    const raw = text(value).trim();
    return raw.length <= 512 && !/\p{Cc}/u.test(raw) ? raw || undefined : undefined;
  };
  for (const item of objects(c.debuggers).slice(0, 128)) {
    const type = text(item.type);
    if (!validId.test(type)) continue;
    debuggers.push({
      type,
      label: metadata(item.label) ?? type,
      languages: strings(item.languages)
        .filter((id) => validId.test(id))
        .slice(0, 64),
      program: metadata(item.program),
      runtime: metadata(item.runtime),
    });
  }
  const result: Extension = {
    id,
    title: text(manifest.displayName) || text(manifest.name),
    version: text(manifest.version),
    scripted: !!(manifest.main || manifest.browser),
    languages: [],
    grammars: [],
    debuggers,
    snippets: [],
    themes: [],
    excluded: [],
    disabled: false,
  };
  for (const lang of objects(c.languages)) {
    const id = text(lang.id);
    if (!/^[\w.+-]{1,80}$/.test(id)) continue;
    const config = lang.configuration ? read(text(lang.configuration)) : "";
    const data = config ? json(config) : {};
    const comments = object(data.comments)
      ? {
          lineComment: text(data.comments.lineComment) || undefined,
          blockComment: pair(data.comments.blockComment),
        }
      : undefined;
    const brackets = Array.isArray(data.brackets)
      ? data.brackets.flatMap((b) => {
          const p = pair(b);
          return p ? [p] : [];
        })
      : [];
    result.languages.push({
      id,
      extensions: strings(lang.extensions),
      filenames: strings(lang.filenames),
      comments,
      brackets,
    });
  }
  for (const g of objects(c.grammars)) {
    const path = text(g.path);
    const source = read(path);
    if (!source || !text(g.scopeName)) continue;
    const normalized = path.endsWith(".json") ? JSON.stringify(json(source)) : source;
    result.grammars.push({
      scope: text(g.scopeName),
      language: text(g.language),
      path,
      source: normalized,
    });
  }
  for (const s of objects(c.snippets)) {
    const data = read(text(s.path));
    if (!data) continue;
    for (const [title, v] of Object.entries(json(data))) {
      if (!object(v)) continue;
      const body = text(v.body) || strings(v.body).join("\n");
      const language = text(s.language) || text(v.scope);
      for (const prefix of [text(v.prefix), ...strings(v.prefix)])
        if (body && prefix) result.snippets.push({ language, title, prefix, body });
    }
  }
  for (const t of objects(c.themes)) {
    const data = read(text(t.path));
    if (!data) continue;
    const item = theme(json(data), text(t.label) || result.title, text(t.uiTheme) !== "vs");
    if (item.rules.length || Object.keys(item.colors).length) result.themes.push(item);
  }
  for (const entry of objects(c.iconThemes)) {
    const path = text(entry.path);
    const source = read(path);
    if (!source) continue;
    const data = json(source);
    const images: Record<string, string> = Object.create(null);
    if (!object(data.iconDefinitions)) continue;
    for (const [name, def] of Object.entries(data.iconDefinitions)) {
      if (!object(def) || !text(def.iconPath).endsWith(".svg")) continue;
      const svg = read(text(def.iconPath), parent(within("", path)!));
      if (
        svg.length < 160000 &&
        /<svg[\s>]/i.test(svg) &&
        !/<(?:script|foreignObject|!DOCTYPE|!ENTITY)\b/i.test(svg)
      )
        images[name] = svg;
    }
    if (!Object.keys(images).length) continue;
    const icons: Icons = {
      images,
      file: text(data.file),
      folder: text(data.folder),
      folderExpanded: text(data.folderExpanded),
      folderNames: dictionary(data.folderNames),
      folderNamesExpanded: dictionary(data.folderNamesExpanded),
      fileNames: dictionary(data.fileNames),
      fileExtensions: dictionary(data.fileExtensions),
      languageIds: dictionary(data.languageIds),
    };
    result.icons = icons;
    break;
  }
  if (!capabilities(result)) throw Error("此扩展没有可用的声明式资源，暂不支持仅依赖脚本的扩展");
  if (JSON.stringify(result).length > 12 * 1024 * 1024) throw Error("扩展资源超过本地存储限制");
  return result;
}
