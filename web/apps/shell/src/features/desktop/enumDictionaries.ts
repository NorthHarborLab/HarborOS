import type { DesktopEnumDictionaries, DesktopEnumDictionary } from "@desktop/contracts";

const BUILTIN_DICTIONARIES: Record<string, DesktopEnumDictionary> = {
  "enum.severity": {
    key: "enum.severity",
    name: "严重级别",
    version: "1",
    items: [
      { value: "info", label: "信息", color: "info" },
      { value: "warning", label: "警告", color: "warning" },
      { value: "critical", label: "严重", color: "danger" },
    ],
  },
  "enum.outcome": {
    key: "enum.outcome",
    name: "操作结果",
    version: "1",
    items: [
      { value: "succeeded", label: "成功", color: "success" },
      { value: "failed", label: "失败", color: "danger" },
      { value: "denied", label: "拒绝", color: "warning" },
    ],
  },
  "enum.enablement": {
    key: "enum.enablement",
    name: "启用状态",
    version: "1",
    items: [
      { value: "enabled", label: "已启用", color: "success" },
      { value: "disabled", label: "已停用", color: "neutral" },
    ],
  },
};

export function createEnumDictionariesBridge(options: {
  signal: AbortSignal;
  active(): boolean;
}): DesktopEnumDictionaries {
  return {
    async get(key) {
      if (!options.active()) {
        throw Object.assign(new Error("枚举字典访问无效"), { code: "FORBIDDEN" });
      }
      return (
        BUILTIN_DICTIONARIES[key] ?? {
          key,
          name: key,
          version: "1",
          items: [],
        }
      );
    },
  };
}
