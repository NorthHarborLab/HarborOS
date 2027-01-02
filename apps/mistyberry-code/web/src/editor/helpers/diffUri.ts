let sequence = 0;

// 脚本 Worker 依赖文件扩展名。两侧预览使用独立地址，不占用工作区中的真实文件名。
export function diffUri(language: string, sourcePath = "") {
  if (language !== "typescript" && language !== "javascript") return;
  const script = language === "typescript" ? "ts" : "js";
  const extension = sourcePath.toLowerCase().endsWith("." + script + "x") ? script + "x" : script;
  return { scheme: "inmemory", authority: "mistyberry-diff", path: "/" + ++sequence + "." + extension };
}
