export interface Icons {
  images: Record<string, string>;
  file?: string;
  folder?: string;
  folderExpanded?: string;
  fileNames?: Record<string, string>;
  fileExtensions?: Record<string, string>;
  folderNames?: Record<string, string>;
  folderNamesExpanded?: Record<string, string>;
  languageIds?: Record<string, string>;
}
export interface Grammar {
  scope: string;
  language: string;
  source: string;
  path: string;
}
export interface EditorLanguage {
  id: string;
  extensions: string[];
  filenames: string[];
  comments?: { lineComment?: string; blockComment?: [string, string] };
  brackets: [string, string][];
}
export interface Snippet {
  language: string;
  title: string;
  prefix: string;
  body: string;
}
export interface Theme {
  label: string;
  dark: boolean;
  colors: Record<string, string>;
  rules: { token: string; foreground: string }[];
}
export interface DebuggerContribution {
  type: string;
  label: string;
  languages: string[];
  program?: string;
  runtime?: string;
}
export interface Extension {
  id: string;
  title: string;
  version: string;
  scripted: boolean;
  languages: EditorLanguage[];
  grammars: Grammar[];
  // 早期 IndexedDB 缓存中未保存调试器声明。
  debuggers?: DebuggerContribution[];
  snippets: Snippet[];
  themes: Theme[];
  icons?: Icons;
  disabled: boolean;
  excluded: string[];
}
export interface Library {
  installed: Extension[];
  icons: string;
  theme: string;
}
export const builtinIcons = "pkief.material-icon-theme";
export const emptyLibrary = (): Library => ({ installed: [], icons: builtinIcons, theme: "" });
export function capabilities(item: Extension) {
  return [
    item.grammars.some((g) => g.language) && "语法高亮",
    item.languages.length && "语言配置",
    item.snippets.length && "代码片段",
    item.themes.length && "配色主题",
    item.debuggers?.length && "调试器声明",
    item.icons && "文件图标",
  ]
    .filter(Boolean)
    .join(" · ");
}
export function iconFor(icons: Icons, path: string, folder: boolean, expanded: boolean) {
  const name = path.split("/").pop()?.toLowerCase() ?? "";
  if (folder)
    return (
      (expanded && icons.folderNamesExpanded?.[name]) ||
      icons.folderNames?.[name] ||
      (expanded && icons.folderExpanded) ||
      icons.folder
    );
  const exact = icons.fileNames?.[name];
  if (typeof exact === "string") return exact;
  for (let dot = name.indexOf("."); dot >= 0; dot = name.indexOf(".", dot + 1)) {
    const value = icons.fileExtensions?.[name.slice(dot + 1)];
    if (typeof value === "string") return value;
  }
  return icons.file;
}
