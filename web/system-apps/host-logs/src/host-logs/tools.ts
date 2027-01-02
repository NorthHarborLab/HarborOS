import type { DesktopHostToolchain, DesktopHostRegistry } from "@mistyberry/desktop-sdk";

const categories: Record<string, string> = {
  runtime: "开发运行时",
  language: "编程语言",
  cli: "命令行工具",
  vcs: "版本管理",
  package: "包管理",
  "package-manager": "包管理",
  tools: "开发工具",
  ai: "AI 助手",
  container: "容器",
  security: "安全工具",
  web: "Web 服务",
  proxy: "反向代理",
  network: "网络工具",
};

export function toolGroups(items: DesktopHostToolchain[]) {
  const groups = new Map<string, DesktopHostToolchain[]>();
  for (const item of items) {
    const label = categories[item.category.toLowerCase()] ?? (item.category || "其他工具");
    const tools = groups.get(label) ?? [];
    tools.push(item);
    groups.set(label, tools);
  }
  return [...groups];
}

// 宿主返回脱敏摘要，表格与悬浮提示也只使用去除凭据和查询参数后的地址。
export function registrySummary(entry: DesktopHostRegistry) {
  if (!entry.source.includes("://")) return entry;
  try {
    const url = new URL(entry.source);
    url.username = "";
    url.password = "";
    url.search = "";
    url.hash = "";
    return { ...entry, source: url.href };
  } catch {
    return { ...entry, source: "地址格式无效" };
  }
}

export async function copyPath(path: string) {
  try {
    await navigator.clipboard.writeText(path);
  } catch {
    // 跨源窗口可能无权使用异步剪贴板。
    const input = document.createElement("textarea");
    input.value = path;
    input.readOnly = true;
    const focus = document.activeElement;
    document.body.append(input);
    try {
      input.select();
      if (!document.execCommand("copy")) throw new Error("剪贴板不可用");
    } finally {
      input.remove();
      if (focus instanceof HTMLElement) focus.focus();
    }
  }
}
