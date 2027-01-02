export const STORAGE_KEYS = {
  lastRootPath: "mistyberry.codeStudio.lastRootPath",
  savedWorkspaces: "mistyberry.codeStudio.workspaces.v1",
} as const;

export const QUICK_OPEN_SCAN_LIMITS = {
  maxDirectories: 36,
  maxFiles: 1500,
} as const;

export const LANGUAGE_DISPLAY_NAMES: Record<string, string> = {
  plaintext: "Plain Text",
  typescript: "TypeScript",
  javascript: "JavaScript",
  json: "JSON",
  html: "HTML",
  css: "CSS",
  scss: "SCSS",
  less: "Less",
  csharp: "C#",
  python: "Python",
  markdown: "Markdown",
  yaml: "YAML",
  xml: "XML",
  sql: "SQL",
  shell: "Shell",
  powershell: "PowerShell",
  dockerfile: "Dockerfile",
  rust: "Rust",
  go: "Go",
  java: "Java",
  cpp: "C++",
  c: "C",
  razor: "Razor",
  handlebars: "Handlebars",
};

export function formatLanguageLabel(language: string | null | undefined): string {
  if (!language) return "Plain Text";
  const key = language.trim().toLowerCase();
  if (key === "vue") return "Vue SFC";
  return LANGUAGE_DISPLAY_NAMES[key] ?? language;
}

export function resolveMonacoLanguage(
  language: string | null | undefined,
  relativePath?: string,
): string {
  const normalized = (language ?? "").trim().toLowerCase();
  if (normalized === "vue" || (relativePath && relativePath.toLowerCase().endsWith(".vue"))) {
    return "html";
  }
  if (normalized === "jsonc" || (relativePath && relativePath.toLowerCase().endsWith(".jsonc"))) {
    return "json";
  }
  return normalized || "plaintext";
}

export function formatByteSize(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) {
    return "0 B";
  }
  if (bytes < 1024) return `${Math.round(bytes)} B`;
  const kib = bytes / 1024;
  if (kib < 1024) return `${kib.toFixed(1)} KiB`;
  const mib = kib / 1024;
  return `${mib.toFixed(2)} MiB`;
}

export function gitStatusTone(
  status: string | null | undefined,
): "warning" | "success" | "danger" | "info" | "neutral" {
  if (!status) return "neutral";
  const upper = status.trim().toUpperCase();
  if (["UU", "AA", "DD", "AU", "UA", "DU", "UD"].includes(upper)) return "warning";
  if (upper.includes("D")) return "danger";
  if (upper.includes("A") || upper.includes("U") || upper === "?" || upper === "??")
    return "success";
  if (upper === "!!") return "neutral";
  return "info";
}
