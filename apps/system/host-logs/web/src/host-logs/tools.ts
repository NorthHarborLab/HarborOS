import { copyTextToClipboard, clipboardMessage } from "@mistyberry/desktop-sdk";
import type { DesktopHostToolchain, DesktopHostRegistry } from "@mistyberry/desktop-sdk";
import { t } from "./i18n";

function categoryLabel(rawCategory: string): string {
  switch (rawCategory.toLowerCase()) {
    case "runtime":
      return t("catRuntime");
    case "language":
      return t("catLanguage");
    case "cli":
      return t("catCli");
    case "vcs":
      return t("catVcs");
    case "package":
    case "package-manager":
      return t("catPackage");
    case "tools":
      return t("catTools");
    case "ai":
      return t("catAi");
    case "container":
      return t("catContainer");
    case "security":
      return t("catSecurity");
    case "web":
      return t("catWeb");
    case "proxy":
      return t("catProxy");
    case "network":
      return t("catNetwork");
    default:
      return rawCategory || t("catOther");
  }
}

export function toolGroups(items: DesktopHostToolchain[]) {
  const groups = new Map<string, DesktopHostToolchain[]>();
  for (const item of items) {
    const label = categoryLabel(item.category);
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
    return { ...entry, source: t("invalidSourceUrl") };
  }
}

export async function copyPath(path: string) {
  if (!(await copyTextToClipboard(path))) throw new Error(clipboardMessage("copyFailed"));
}
