// 只识别入口后缀。是否支持文件中的语法由本机 Node 的类型擦除能力决定。
export function isTypeScriptEntry(path: string): boolean {
  return /\.[cm]?ts$/u.test(path) && !/\.d\.[cm]?ts$/u.test(path);
}

export function debugLanguage(path: string): "pdb" | "node" | "gdb" | undefined {
  if (path.endsWith(".py")) return "pdb";
  if (/\.[cm]?js$/u.test(path) || isTypeScriptEntry(path)) return "node";
  if (/\.(?:c|cc|cpp|cxx|C|c\+\+)$/u.test(path)) return "gdb";
}
