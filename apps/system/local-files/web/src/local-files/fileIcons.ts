import {
  Binary,
  BookOpen,
  BookOpenText,
  Box,
  Braces,
  CodeXml,
  Cog,
  Container,
  Cpu,
  Database,
  File,
  FileArchive,
  FileAudio,
  FileBadge,
  FileCode,
  FileCode2,
  FileCog,
  FileImage,
  FileJson2,
  FileKey2,
  FileLock2,
  FileSpreadsheet,
  FileSymlink,
  FileTerminal,
  FileText,
  FileType2,
  FileVideo2,
  FlaskConical,
  Folder,
  FolderCode,
  FolderCog,
  FolderGit2,
  FolderLock,
  GitBranch,
  Globe,
  Hammer,
  House,
  KeyRound,
  Layers,
  Package,
  Package2,
  Palette,
  Presentation,
  Scale,
  ScrollText,
  ServerCog,
  Settings2,
  ShieldCheck,
  SlidersHorizontal,
  Table2,
} from "lucide-vue-next";
import type { Component } from "vue";
import type { HighlightLanguage } from "./syntaxHighlight";

export type FileEntryKind = "file" | "directory" | "symlink";

export type FilePreviewKind =
  | "code"
  | "markdown"
  | "json"
  | "xml"
  | "image"
  | "audio"
  | "video"
  | "binary";

export interface FileVisualInfo {
  category: string;
  label: string;
  icon: Component;
  colorVar: string;
  previewKind: FilePreviewKind;
  language: HighlightLanguage;
  supportsSourcePreview?: boolean;
}

export interface FileVisualInput {
  name: string;
  entryKind?: FileEntryKind;
  extension?: string | null;
}

/**
 * Dual-mode semantic CSS color variables (Windows 11 Fluent Light Mica & Dark Neutral Mica).
 * Zero hardcoded hex colors; every expression derives from theme CSS custom properties.
 */
const PALETTE = {
  blue: "var(--info)",
  accent: "var(--accent)",
  cyan: "color-mix(in srgb, var(--info) 58%, var(--success))",
  teal: "color-mix(in srgb, var(--success) 62%, var(--info))",
  green: "var(--success)",
  amber: "var(--warning)",
  orange: "color-mix(in srgb, var(--warning) 62%, var(--danger))",
  red: "var(--danger)",
  purple: "color-mix(in srgb, var(--info) 52%, var(--danger))",
  magenta: "color-mix(in srgb, var(--danger) 68%, var(--info))",
  slate: "color-mix(in srgb, var(--info) 35%, var(--text-muted))",
  muted: "var(--text-muted)",
} as const;

const DIRECTORY_VISUALS: Readonly<Record<string, FileVisualInfo>> = {
  ".git": {
    category: "dir-git",
    label: "Git 仓库目录",
    icon: FolderGit2,
    colorVar: PALETTE.orange,
    previewKind: "binary",
    language: "plaintext",
  },
  ".github": {
    category: "dir-git",
    label: "Git 配置目录",
    icon: FolderGit2,
    colorVar: PALETTE.orange,
    previewKind: "binary",
    language: "plaintext",
  },
  node_modules: {
    category: "dir-node-modules",
    label: "Node 依赖目录",
    icon: Package,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  src: {
    category: "dir-src",
    label: "源码目录",
    icon: FolderCode,
    colorVar: PALETTE.accent,
    previewKind: "binary",
    language: "plaintext",
  },
  docs: {
    category: "dir-docs",
    label: "文档目录",
    icon: BookOpenText,
    colorVar: PALETTE.cyan,
    previewKind: "binary",
    language: "plaintext",
  },
  tests: {
    category: "dir-tests",
    label: "测试目录",
    icon: FlaskConical,
    colorVar: PALETTE.green,
    previewKind: "binary",
    language: "plaintext",
  },
  test: {
    category: "dir-tests",
    label: "测试目录",
    icon: FlaskConical,
    colorVar: PALETTE.green,
    previewKind: "binary",
    language: "plaintext",
  },
  __tests__: {
    category: "dir-tests",
    label: "测试目录",
    icon: FlaskConical,
    colorVar: PALETTE.green,
    previewKind: "binary",
    language: "plaintext",
  },
  etc: {
    category: "dir-etc",
    label: "系统配置目录",
    icon: FolderCog,
    colorVar: PALETTE.slate,
    previewKind: "binary",
    language: "plaintext",
  },
  home: {
    category: "dir-home",
    label: "用户主目录",
    icon: House,
    colorVar: PALETTE.blue,
    previewKind: "binary",
    language: "plaintext",
  },
  root: {
    category: "dir-root",
    label: "Root 主目录",
    icon: FolderLock,
    colorVar: PALETTE.red,
    previewKind: "binary",
    language: "plaintext",
  },
};

const DEFAULT_DIRECTORY_VISUAL: FileVisualInfo = {
  category: "directory",
  label: "文件夹",
  icon: Folder,
  colorVar: PALETTE.blue,
  previewKind: "binary",
  language: "plaintext",
};

const SYMLINK_VISUAL: FileVisualInfo = {
  category: "symlink",
  label: "符号链接",
  icon: FileSymlink,
  colorVar: PALETTE.cyan,
  previewKind: "binary",
  language: "plaintext",
};

const EXTENSION_VISUALS: Readonly<Record<string, FileVisualInfo>> = {
  // 1. C#
  ".cs": {
    category: "csharp",
    label: "C# 源码",
    icon: FileCode2,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "csharp",
  },
  ".csx": {
    category: "csharp",
    label: "C# 脚本",
    icon: FileCode2,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "csharp",
  },

  // 2. Python
  ".py": {
    category: "python",
    label: "Python 脚本",
    icon: FileCode,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "python",
  },
  ".pyi": {
    category: "python",
    label: "Python 类型存根",
    icon: FileCode,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "python",
  },

  // 3. Shell
  ".sh": {
    category: "shell",
    label: "Shell 脚本",
    icon: FileTerminal,
    colorVar: PALETTE.green,
    previewKind: "code",
    language: "shell",
  },
  ".bash": {
    category: "shell",
    label: "Bash 脚本",
    icon: FileTerminal,
    colorVar: PALETTE.green,
    previewKind: "code",
    language: "shell",
  },
  ".zsh": {
    category: "shell",
    label: "Zsh 脚本",
    icon: FileTerminal,
    colorVar: PALETTE.green,
    previewKind: "code",
    language: "shell",
  },
  ".fish": {
    category: "shell",
    label: "Fish 脚本",
    icon: FileTerminal,
    colorVar: PALETTE.green,
    previewKind: "code",
    language: "shell",
  },
  ".ps1": {
    category: "shell",
    label: "PowerShell 脚本",
    icon: FileTerminal,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "shell",
  },

  // 4. TypeScript
  ".ts": {
    category: "typescript",
    label: "TypeScript 源码",
    icon: FileCode2,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "typescript",
  },
  ".tsx": {
    category: "typescript",
    label: "TSX 组件源码",
    icon: FileCode2,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "typescript",
  },
  ".mts": {
    category: "typescript",
    label: "TypeScript ES 模块",
    icon: FileCode2,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "typescript",
  },
  ".cts": {
    category: "typescript",
    label: "TypeScript CJS 模块",
    icon: FileCode2,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "typescript",
  },

  // 5. JavaScript
  ".js": {
    category: "javascript",
    label: "JavaScript 源码",
    icon: FileCode,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "javascript",
  },
  ".jsx": {
    category: "javascript",
    label: "JSX 组件源码",
    icon: FileCode,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "javascript",
  },
  ".mjs": {
    category: "javascript",
    label: "JavaScript ES 模块",
    icon: FileCode,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "javascript",
  },
  ".cjs": {
    category: "javascript",
    label: "JavaScript CJS 模块",
    icon: FileCode,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "javascript",
  },

  // 6. Vue
  ".vue": {
    category: "vue",
    label: "Vue 单文件组件",
    icon: Layers,
    colorVar: PALETTE.teal,
    previewKind: "code",
    language: "vue",
  },

  // 7. Rust
  ".rs": {
    category: "rust",
    label: "Rust 源码",
    icon: Cog,
    colorVar: PALETTE.orange,
    previewKind: "code",
    language: "rust",
  },

  // 8. Go
  ".go": {
    category: "go",
    label: "Go 源码",
    icon: Box,
    colorVar: PALETTE.cyan,
    previewKind: "code",
    language: "go",
  },

  // 9. Java / Kotlin
  ".java": {
    category: "java",
    label: "Java 源码",
    icon: FileCode2,
    colorVar: PALETTE.orange,
    previewKind: "code",
    language: "java",
  },
  ".kt": {
    category: "java",
    label: "Kotlin 源码",
    icon: FileCode2,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "java",
  },
  ".kts": {
    category: "java",
    label: "Kotlin 脚本",
    icon: FileCode2,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "java",
  },

  // 10. C / C++
  ".c": {
    category: "cpp",
    label: "C 源码",
    icon: Cpu,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "cpp",
  },
  ".cpp": {
    category: "cpp",
    label: "C++ 源码",
    icon: Cpu,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "cpp",
  },
  ".cc": {
    category: "cpp",
    label: "C++ 源码",
    icon: Cpu,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "cpp",
  },
  ".h": {
    category: "cpp",
    label: "C/C++ 头文件",
    icon: Cpu,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "cpp",
  },
  ".hpp": {
    category: "cpp",
    label: "C++ 头文件",
    icon: Cpu,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "cpp",
  },

  // 11. SQL
  ".sql": {
    category: "sql",
    label: "SQL 脚本",
    icon: Database,
    colorVar: PALETTE.cyan,
    previewKind: "code",
    language: "sql",
  },

  // 12. JSON / JSONC / JSONL
  ".json": {
    category: "json",
    label: "JSON 数据",
    icon: FileJson2,
    colorVar: PALETTE.amber,
    previewKind: "json",
    language: "json",
  },
  ".jsonc": {
    category: "jsonc",
    label: "JSONC 配置",
    icon: FileJson2,
    colorVar: PALETTE.amber,
    previewKind: "json",
    language: "jsonc",
  },
  ".jsonl": {
    category: "jsonl",
    label: "JSON Lines 数据",
    icon: Braces,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "json",
  },

  // 13. XML & SVG
  ".xml": {
    category: "xml",
    label: "XML 文档",
    icon: CodeXml,
    colorVar: PALETTE.orange,
    previewKind: "xml",
    language: "xml",
  },
  ".xaml": {
    category: "xml",
    label: "XAML 界面文档",
    icon: CodeXml,
    colorVar: PALETTE.blue,
    previewKind: "xml",
    language: "xml",
  },
  ".plist": {
    category: "xml",
    label: "Property List 配置",
    icon: CodeXml,
    colorVar: PALETTE.slate,
    previewKind: "xml",
    language: "xml",
  },
  ".svg": {
    category: "svg",
    label: "SVG 矢量图形",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "xml",
    supportsSourcePreview: true,
  },

  // 14. YAML
  ".yaml": {
    category: "yaml",
    label: "YAML 配置",
    icon: SlidersHorizontal,
    colorVar: PALETTE.magenta,
    previewKind: "code",
    language: "yaml",
  },
  ".yml": {
    category: "yaml",
    label: "YAML 配置",
    icon: SlidersHorizontal,
    colorVar: PALETTE.magenta,
    previewKind: "code",
    language: "yaml",
  },

  // 15. TOML
  ".toml": {
    category: "toml",
    label: "TOML 配置",
    icon: FileCog,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "toml",
  },

  // 16. INI / Conf / Properties
  ".ini": {
    category: "config",
    label: "INI 配置",
    icon: Settings2,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "ini",
  },
  ".conf": {
    category: "config",
    label: "系统配置文件",
    icon: Settings2,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "ini",
  },
  ".cfg": {
    category: "config",
    label: "配置文件",
    icon: Settings2,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "ini",
  },
  ".properties": {
    category: "config",
    label: "属性配置文件",
    icon: Settings2,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "ini",
  },

  // 17. HTML
  ".html": {
    category: "html",
    label: "HTML 页面",
    icon: Globe,
    colorVar: PALETTE.orange,
    previewKind: "code",
    language: "html",
  },
  ".htm": {
    category: "html",
    label: "HTML 页面",
    icon: Globe,
    colorVar: PALETTE.orange,
    previewKind: "code",
    language: "html",
  },

  // 18. CSS / SCSS / LESS
  ".css": {
    category: "css",
    label: "CSS 样式表",
    icon: Palette,
    colorVar: PALETTE.blue,
    previewKind: "code",
    language: "css",
  },
  ".scss": {
    category: "css",
    label: "SCSS 样式表",
    icon: Palette,
    colorVar: PALETTE.magenta,
    previewKind: "code",
    language: "css",
  },
  ".less": {
    category: "css",
    label: "Less 样式表",
    icon: Palette,
    colorVar: PALETTE.purple,
    previewKind: "code",
    language: "css",
  },

  // 19. Markdown
  ".md": {
    category: "markdown",
    label: "Markdown 文档",
    icon: FileText,
    colorVar: PALETTE.blue,
    previewKind: "markdown",
    language: "markdown",
  },
  ".mdx": {
    category: "markdown",
    label: "MDX 文档",
    icon: FileText,
    colorVar: PALETTE.blue,
    previewKind: "markdown",
    language: "markdown",
  },

  // 20. Text & Logs
  ".txt": {
    category: "text",
    label: "纯文本文档",
    icon: FileText,
    colorVar: PALETTE.muted,
    previewKind: "code",
    language: "plaintext",
  },
  ".log": {
    category: "log",
    label: "运行日志",
    icon: ScrollText,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "plaintext",
  },
  ".out": {
    category: "log",
    label: "输出日志",
    icon: ScrollText,
    colorVar: PALETTE.slate,
    previewKind: "code",
    language: "plaintext",
  },
  ".err": {
    category: "log",
    label: "错误日志",
    icon: ScrollText,
    colorVar: PALETTE.red,
    previewKind: "code",
    language: "plaintext",
  },

  // 21. Tabular Data
  ".csv": {
    category: "tabular",
    label: "CSV 表格数据",
    icon: Table2,
    colorVar: PALETTE.green,
    previewKind: "code",
    language: "plaintext",
  },
  ".tsv": {
    category: "tabular",
    label: "TSV 表格数据",
    icon: Table2,
    colorVar: PALETTE.green,
    previewKind: "code",
    language: "plaintext",
  },

  // 22. Spreadsheet / Office
  ".xls": {
    category: "spreadsheet",
    label: "Excel 电子表格",
    icon: FileSpreadsheet,
    colorVar: PALETTE.green,
    previewKind: "binary",
    language: "plaintext",
  },
  ".xlsx": {
    category: "spreadsheet",
    label: "Excel 电子表格",
    icon: FileSpreadsheet,
    colorVar: PALETTE.green,
    previewKind: "binary",
    language: "plaintext",
  },
  ".doc": {
    category: "office-doc",
    label: "Word 文档",
    icon: FileType2,
    colorVar: PALETTE.blue,
    previewKind: "binary",
    language: "plaintext",
  },
  ".docx": {
    category: "office-doc",
    label: "Word 文档",
    icon: FileType2,
    colorVar: PALETTE.blue,
    previewKind: "binary",
    language: "plaintext",
  },
  ".ppt": {
    category: "presentation",
    label: "演示文稿",
    icon: Presentation,
    colorVar: PALETTE.orange,
    previewKind: "binary",
    language: "plaintext",
  },
  ".pptx": {
    category: "presentation",
    label: "演示文稿",
    icon: Presentation,
    colorVar: PALETTE.orange,
    previewKind: "binary",
    language: "plaintext",
  },

  // 23. PDF
  ".pdf": {
    category: "pdf",
    label: "PDF 文档",
    icon: FileBadge,
    colorVar: PALETTE.red,
    previewKind: "binary",
    language: "plaintext",
  },

  // 24. Security / Certificates / Keys
  ".pem": {
    category: "security-cert",
    label: "PEM 证书/密钥",
    icon: FileKey2,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "plaintext",
  },
  ".crt": {
    category: "security-cert",
    label: "X.509 证书",
    icon: FileKey2,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "plaintext",
  },
  ".cer": {
    category: "security-cert",
    label: "数字证书",
    icon: FileKey2,
    colorVar: PALETTE.amber,
    previewKind: "code",
    language: "plaintext",
  },
  ".key": {
    category: "security-cert",
    label: "私钥文件",
    icon: FileKey2,
    colorVar: PALETTE.red,
    previewKind: "code",
    language: "plaintext",
  },
  ".pub": {
    category: "security-cert",
    label: "公钥文件",
    icon: FileKey2,
    colorVar: PALETTE.teal,
    previewKind: "code",
    language: "plaintext",
  },
  ".krl": {
    category: "security-cert",
    label: "SSH 密钥吊销列表",
    icon: ShieldCheck,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },

  // 25. Database
  ".db": {
    category: "database",
    label: "数据库文件",
    icon: Database,
    colorVar: PALETTE.cyan,
    previewKind: "binary",
    language: "plaintext",
  },
  ".sqlite": {
    category: "database",
    label: "SQLite 数据库",
    icon: Database,
    colorVar: PALETTE.cyan,
    previewKind: "binary",
    language: "plaintext",
  },
  ".sqlite3": {
    category: "database",
    label: "SQLite3 数据库",
    icon: Database,
    colorVar: PALETTE.cyan,
    previewKind: "binary",
    language: "plaintext",
  },

  // 26. Archives & Linux Packages
  ".zip": {
    category: "archive",
    label: "ZIP 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".tar": {
    category: "archive",
    label: "TAR 归档包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".gz": {
    category: "archive",
    label: "GZip 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".bz2": {
    category: "archive",
    label: "BZip2 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".xz": {
    category: "archive",
    label: "XZ 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".7z": {
    category: "archive",
    label: "7-Zip 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".rar": {
    category: "archive",
    label: "RAR 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".tgz": {
    category: "archive",
    label: "TGZ 压缩包",
    icon: FileArchive,
    colorVar: PALETTE.amber,
    previewKind: "binary",
    language: "plaintext",
  },
  ".deb": {
    category: "archive",
    label: "Debian 软件包",
    icon: Package2,
    colorVar: PALETTE.orange,
    previewKind: "binary",
    language: "plaintext",
  },
  ".rpm": {
    category: "archive",
    label: "RPM 软件包",
    icon: Package2,
    colorVar: PALETTE.red,
    previewKind: "binary",
    language: "plaintext",
  },

  // 27. Images
  ".png": {
    category: "image",
    label: "PNG 图片",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".jpg": {
    category: "image",
    label: "JPEG 图片",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".jpeg": {
    category: "image",
    label: "JPEG 图片",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".gif": {
    category: "image",
    label: "GIF 动图",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".webp": {
    category: "image",
    label: "WebP 图片",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".bmp": {
    category: "image",
    label: "BMP 位图",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".ico": {
    category: "image",
    label: "图标文件",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },
  ".avif": {
    category: "image",
    label: "AVIF 图片",
    icon: FileImage,
    colorVar: PALETTE.magenta,
    previewKind: "image",
    language: "plaintext",
  },

  // 28. Video
  ".mp4": {
    category: "video",
    label: "MP4 视频",
    icon: FileVideo2,
    colorVar: PALETTE.purple,
    previewKind: "video",
    language: "plaintext",
  },
  ".mkv": {
    category: "video",
    label: "MKV 视频",
    icon: FileVideo2,
    colorVar: PALETTE.purple,
    previewKind: "video",
    language: "plaintext",
  },
  ".avi": {
    category: "video",
    label: "AVI 视频",
    icon: FileVideo2,
    colorVar: PALETTE.purple,
    previewKind: "video",
    language: "plaintext",
  },
  ".mov": {
    category: "video",
    label: "QuickTime 视频",
    icon: FileVideo2,
    colorVar: PALETTE.purple,
    previewKind: "video",
    language: "plaintext",
  },
  ".webm": {
    category: "video",
    label: "WebM 视频",
    icon: FileVideo2,
    colorVar: PALETTE.purple,
    previewKind: "video",
    language: "plaintext",
  },
  ".ogv": {
    category: "video",
    label: "Ogg 视频",
    icon: FileVideo2,
    colorVar: PALETTE.purple,
    previewKind: "video",
    language: "plaintext",
  },

  // 29. Audio
  ".mp3": {
    category: "audio",
    label: "MP3 音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },
  ".wav": {
    category: "audio",
    label: "WAV 音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },
  ".flac": {
    category: "audio",
    label: "FLAC 无损音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },
  ".ogg": {
    category: "audio",
    label: "OGG 音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },
  ".m4a": {
    category: "audio",
    label: "M4A 音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },
  ".aac": {
    category: "audio",
    label: "AAC 音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },
  ".opus": {
    category: "audio",
    label: "Opus 音频",
    icon: FileAudio,
    colorVar: PALETTE.teal,
    previewKind: "audio",
    language: "plaintext",
  },

  // 30. Binary / Executable
  ".dll": {
    category: "binary",
    label: "动态链接库",
    icon: Binary,
    colorVar: PALETTE.slate,
    previewKind: "binary",
    language: "plaintext",
  },
  ".so": {
    category: "binary",
    label: "Linux 共享库",
    icon: Binary,
    colorVar: PALETTE.slate,
    previewKind: "binary",
    language: "plaintext",
  },
  ".exe": {
    category: "binary",
    label: "可执行程序",
    icon: Binary,
    colorVar: PALETTE.slate,
    previewKind: "binary",
    language: "plaintext",
  },
  ".bin": {
    category: "binary",
    label: "二进制镜像",
    icon: Binary,
    colorVar: PALETTE.slate,
    previewKind: "binary",
    language: "plaintext",
  },
  ".wasm": {
    category: "binary",
    label: "WebAssembly 模块",
    icon: Binary,
    colorVar: PALETTE.purple,
    previewKind: "binary",
    language: "plaintext",
  },
};

const DEFAULT_FILE_VISUAL: FileVisualInfo = {
  category: "file",
  label: "文件",
  icon: File,
  colorVar: PALETTE.muted,
  previewKind: "binary",
  language: "plaintext",
};

function extractBasename(nameOrPath: string): string {
  const trimmed = nameOrPath.trim().replace(/\/+$/, "");
  if (!trimmed) return "";
  const slashIdx = Math.max(trimmed.lastIndexOf("/"), trimmed.lastIndexOf("\\"));
  return slashIdx === -1 ? trimmed : trimmed.slice(slashIdx + 1);
}

function normalizeExtension(basename: string, explicitExtension?: string | null): string {
  if (explicitExtension && explicitExtension.trim()) {
    const raw = explicitExtension.trim().toLowerCase();
    return raw.startsWith(".") ? raw : `.${raw}`;
  }
  const dotIdx = basename.lastIndexOf(".");
  if (dotIdx <= 0) return "";
  return basename.slice(dotIdx).toLowerCase();
}

function matchExactOrPatternFilename(basename: string): FileVisualInfo | null {
  const lower = basename.toLowerCase();

  // Container build files: Dockerfile / Containerfile
  if (
    lower === "dockerfile" ||
    lower === "containerfile" ||
    lower.startsWith("dockerfile.") ||
    lower.startsWith("containerfile.") ||
    lower.endsWith(".dockerfile")
  ) {
    return {
      category: "dockerfile",
      label: "容器构建文件",
      icon: Container,
      colorVar: PALETTE.blue,
      previewKind: "code",
      language: "dockerfile",
    };
  }

  // Docker Compose: compose.yaml / docker-compose.yml
  if (/^(?:docker-)?compose(?:\.[a-z0-9_-]+)?\.ya?ml$/i.test(basename)) {
    return {
      category: "docker-compose",
      label: "容器编排配置",
      icon: Layers,
      colorVar: PALETTE.cyan,
      previewKind: "code",
      language: "yaml",
    };
  }

  // Build files: Makefile / CMakeLists.txt
  if (
    lower === "makefile" ||
    lower === "gnumakefile" ||
    lower === "cmakelists.txt" ||
    lower === "justfile"
  ) {
    return {
      category: "build-script",
      label: "构建脚本",
      icon: Hammer,
      colorVar: PALETTE.orange,
      previewKind: "code",
      language: "shell",
    };
  }

  // Git metadata: .gitignore / .gitattributes / .gitmodules
  if (lower === ".gitignore" || lower === ".gitattributes" || lower === ".gitmodules") {
    return {
      category: "git-config",
      label: "Git 配置文件",
      icon: GitBranch,
      colorVar: PALETTE.orange,
      previewKind: "code",
      language: "ini",
    };
  }

  // Shell dotfiles
  if (
    lower === ".bashrc" ||
    lower === ".bash_profile" ||
    lower === ".profile" ||
    lower === ".zshrc"
  ) {
    return {
      category: "shell",
      label: "Shell 环境脚本",
      icon: FileTerminal,
      colorVar: PALETTE.green,
      previewKind: "code",
      language: "shell",
    };
  }

  // Environment files: .env / .env.*
  if (lower === ".env" || lower.startsWith(".env.")) {
    return {
      category: "env",
      label: "环境变量配置",
      icon: KeyRound,
      colorVar: PALETTE.amber,
      previewKind: "code",
      language: "ini",
    };
  }

  // Node package manifest
  if (lower === "package.json") {
    return {
      category: "npm-package",
      label: "Node 包清单",
      icon: Package2,
      colorVar: PALETTE.green,
      previewKind: "json",
      language: "json",
    };
  }

  // Dependency lockfiles
  if (lower === "pnpm-lock.yaml") {
    return {
      category: "lockfile",
      label: "pnpm 依赖锁文件",
      icon: FileLock2,
      colorVar: PALETTE.amber,
      previewKind: "code",
      language: "yaml",
    };
  }
  if (lower === "package-lock.json" || lower === "packages.lock.json") {
    return {
      category: "lockfile",
      label: "依赖锁文件",
      icon: FileLock2,
      colorVar: PALETTE.amber,
      previewKind: "json",
      language: "json",
    };
  }
  if (lower === "cargo.lock") {
    return {
      category: "lockfile",
      label: "Cargo 依赖锁文件",
      icon: FileLock2,
      colorVar: PALETTE.amber,
      previewKind: "code",
      language: "toml",
    };
  }

  // TypeScript / JS project config
  if (
    lower === "tsconfig.json" ||
    lower === "jsconfig.json" ||
    /^tsconfig\.[a-z0-9_.-]+\.json$/.test(lower)
  ) {
    return {
      category: "tsconfig",
      label: "TypeScript 配置",
      icon: FileCog,
      colorVar: PALETTE.blue,
      previewKind: "json",
      language: "jsonc",
    };
  }

  // README
  if (
    lower === "readme" ||
    lower === "readme.md" ||
    lower === "readme.mdx" ||
    lower === "readme.txt"
  ) {
    const isPlain = lower.endsWith(".txt");
    return {
      category: "readme",
      label: "项目说明文档",
      icon: BookOpen,
      colorVar: PALETTE.blue,
      previewKind: isPlain ? "code" : "markdown",
      language: isPlain ? "plaintext" : "markdown",
    };
  }

  // LICENSE
  if (
    lower === "license" ||
    lower === "license.md" ||
    lower === "license.txt" ||
    lower === "copying"
  ) {
    const isMd = lower.endsWith(".md");
    return {
      category: "license",
      label: "开源许可证",
      icon: Scale,
      colorVar: PALETTE.amber,
      previewKind: isMd ? "markdown" : "code",
      language: isMd ? "markdown" : "plaintext",
    };
  }

  // Nginx config
  if (lower === "nginx.conf" || lower.endsWith(".nginx.conf")) {
    return {
      category: "nginx-config",
      label: "Nginx 服务配置",
      icon: ServerCog,
      colorVar: PALETTE.green,
      previewKind: "code",
      language: "ini",
    };
  }

  // Systemd units (*.service / *.socket / *.timer / *.target / *.mount)
  if (/\.(?:service|socket|timer|target|mount)$/.test(lower)) {
    return {
      category: "systemd-unit",
      label: "Systemd 单元配置",
      icon: Cog,
      colorVar: PALETTE.teal,
      previewKind: "code",
      language: "ini",
    };
  }

  // .NET MSBuild / Solution XML (*.csproj / *.slnx / *.props / *.targets)
  if (/\.(?:csproj|fsproj|vbproj|slnx|props|targets)$/.test(lower)) {
    return {
      category: "dotnet-project",
      label: ".NET 工程配置",
      icon: Cpu,
      colorVar: PALETTE.purple,
      previewKind: "xml",
      language: "xml",
    };
  }

  // Standard Linux /etc extensionless text configs
  if (
    lower === "hosts" ||
    lower === "fstab" ||
    lower === "hostname" ||
    lower === "passwd" ||
    lower === "group" ||
    lower === "os-release" ||
    lower === "sudoers" ||
    lower === "crontab"
  ) {
    return {
      category: "linux-config",
      label: "Linux 系统配置",
      icon: Settings2,
      colorVar: PALETTE.slate,
      previewKind: "code",
      language: "ini",
    };
  }

  return null;
}

export function resolveFileVisual(input: FileVisualInput): FileVisualInfo;
export function resolveFileVisual(
  name: string,
  entryKind?: FileEntryKind,
  extension?: string | null,
): FileVisualInfo;
export function resolveFileVisual(
  inputOrName: FileVisualInput | string,
  entryKindArg: FileEntryKind = "file",
  extensionArg?: string | null,
): FileVisualInfo {
  const rawName = typeof inputOrName === "string" ? inputOrName : inputOrName.name;
  const entryKind =
    typeof inputOrName === "string" ? entryKindArg : (inputOrName.entryKind ?? "file");
  const rawExtension = typeof inputOrName === "string" ? extensionArg : inputOrName.extension;

  if (entryKind === "symlink") {
    return SYMLINK_VISUAL;
  }

  const basename = extractBasename(rawName);
  if (entryKind === "directory") {
    const dirMatch = DIRECTORY_VISUALS[basename.toLowerCase()];
    return dirMatch ?? DEFAULT_DIRECTORY_VISUAL;
  }

  const exactMatch = matchExactOrPatternFilename(basename);
  if (exactMatch) {
    return exactMatch;
  }

  const ext = normalizeExtension(basename, rawExtension);
  if (ext && EXTENSION_VISUALS[ext]) {
    return EXTENSION_VISUALS[ext];
  }

  return DEFAULT_FILE_VISUAL;
}

export function isTextPreviewable(visual: FileVisualInfo): boolean {
  return (
    visual.previewKind === "code" ||
    visual.previewKind === "markdown" ||
    visual.previewKind === "json" ||
    visual.previewKind === "xml" ||
    visual.supportsSourcePreview === true
  );
}

export function isMediaPreviewable(visual: FileVisualInfo): boolean {
  return (
    visual.previewKind === "image" ||
    visual.previewKind === "audio" ||
    visual.previewKind === "video"
  );
}
