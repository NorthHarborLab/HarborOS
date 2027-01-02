import type { DesktopDevEditor } from "@mistyberry/desktop-sdk";
import type { InjectionKey, ShallowRef } from "vue";

export type LanguageTools = Partial<Pick<DesktopDevEditor, "listLspServers" | "listDapAdapters">>;
export const languageToolsKey: InjectionKey<{
  api: ShallowRef<LanguageTools | undefined>;
  visible: () => boolean;
}> = Symbol("languageTools");

export interface LanguagePack {
  label: string;
  query: string;
  serverId: string;
  adapterId: string;
  syntax: string;
  syntaxEn: string;
}

export const languagePacks: readonly LanguagePack[] = [
  {
    label: ".NET / C#",
    query: "csharp",
    serverId: "csharp-ls",
    adapterId: "netcoredbg",
    syntax: "C# 语法与 Roslyn 项目分析",
    syntaxEn: "C# syntax and Roslyn project analysis",
  },
  {
    label: "Node.js / TypeScript",
    query: "typescript",
    serverId: "typescript-language-server",
    adapterId: "node-inspector",
    syntax: "JavaScript、TypeScript 与 JSX / TSX",
    syntaxEn: "JavaScript, TypeScript and JSX / TSX",
  },
  {
    label: "Vue 3",
    query: "Vue.volar",
    serverId: "vue-language-server",
    adapterId: "node-inspector",
    syntax: "单文件组件中的模板、脚本与样式",
    syntaxEn: "Templates, scripts and styles in single-file components",
  },
  {
    label: "Python",
    query: "python",
    serverId: "pyright-langserver",
    adapterId: "debugpy",
    syntax: "Python 语法、缩进与类型标注",
    syntaxEn: "Python syntax, indentation and type hints",
  },
  {
    label: "Go",
    query: "golang.go",
    serverId: "gopls",
    adapterId: "dlv",
    syntax: "Go 源文件与模块声明",
    syntaxEn: "Go source and module declarations",
  },
  {
    label: "Rust",
    query: "rust-analyzer",
    serverId: "rust-analyzer",
    adapterId: "lldb-dap",
    syntax: "Rust 宏、生命周期与类型",
    syntaxEn: "Rust macros, lifetimes and types",
  },
  {
    label: "C / C++",
    query: "clangd",
    serverId: "clangd",
    adapterId: "gdb",
    syntax: "C / C++ 头文件与预处理指令",
    syntaxEn: "C / C++ headers and preprocessor directives",
  },
  {
    label: "Java",
    query: "redhat.java",
    serverId: "jdtls",
    adapterId: "java",
    syntax: "Java 类、注解与泛型",
    syntaxEn: "Java classes, annotations and generics",
  },
];
