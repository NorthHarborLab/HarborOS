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
  "enum.activation-state": {
    key: "enum.activation-state",
    name: "启用状态",
    version: "1",
    items: [
      { value: "true", label: "启用", color: "success" },
      { value: "false", label: "停用", color: "neutral" },
    ],
  },
  "enum.availability-state": {
    key: "enum.availability-state",
    name: "可用状态",
    version: "1",
    items: [
      { value: "true", label: "可用", color: "success" },
      { value: "false", label: "不可用", color: "danger" },
    ],
  },
  "enum.default-state": {
    key: "enum.default-state",
    name: "默认状态",
    version: "1",
    items: [
      { value: "true", label: "默认", color: "primary" },
      { value: "false", label: "非默认", color: "neutral" },
    ],
  },
  "enum.permission-state": {
    key: "enum.permission-state",
    name: "允许状态",
    version: "1",
    items: [
      { value: "true", label: "允许", color: "success" },
      { value: "false", label: "禁止", color: "danger" },
    ],
  },
  "enum.ai-execution-status": {
    key: "enum.ai-execution-status",
    name: "AI 执行状态",
    version: "1",
    items: [
      { value: "pending", label: "排队中", color: "warning" },
      { value: "processing", label: "执行中", color: "primary" },
      { value: "running", label: "执行中", color: "primary" },
      { value: "succeeded", label: "已完成", color: "success" },
      { value: "success", label: "已完成", color: "success" },
      { value: "completed", label: "已完成", color: "success" },
      { value: "failed", label: "失败", color: "danger" },
      { value: "cancelled", label: "已取消", color: "neutral" },
      { value: "interrupted", label: "已中断", color: "warning" },
      { value: "unknown", label: "状态未知", color: "warning" },
      { value: "skipped", label: "已跳过", color: "neutral" },
    ],
  },
  "enum.ai-source": {
    key: "enum.ai-source",
    name: "AI 调用来源",
    version: "1",
    items: [
      { value: "ai", label: "AI 调用", color: "primary" },
      { value: "video", label: "视频任务", color: "info" },
      { value: "admin", label: "管理后台", color: "warning" },
      { value: "customer", label: "客户请求", color: "success" },
      { value: "image", label: "图片生成", color: "info" },
      { value: "3d", label: "三维生成", color: "info" },
      { value: "embedding", label: "向量化", color: "primary" },
    ],
  },
  "enum.task-status": {
    key: "enum.task-status",
    name: "桌面任务状态",
    version: "1",
    items: [
      { value: "running", label: "进行中", color: "primary" },
      { value: "completed", label: "已完成", color: "success" },
      { value: "failed", label: "失败", color: "danger" },
      { value: "cancelled", label: "已取消", color: "neutral" },
      { value: "interrupted", label: "已中断", color: "warning" },
    ],
  },
  "enum.identity-user-status": {
    key: "enum.identity-user-status",
    name: "用户状态",
    version: "1",
    items: [
      { value: "active", label: "已启用", color: "success" },
      { value: "inactive", label: "已停用", color: "neutral" },
      { value: "archived", label: "已归档", color: "warning" },
    ],
  },
  "enum.identity-authentication-step": {
    key: "enum.identity-authentication-step",
    name: "身份认证阶段",
    version: "1",
    items: [
      { value: "authenticated", label: "已认证", color: "success" },
      { value: "bind-mfa", label: "绑定 MFA", color: "warning" },
      { value: "change-password", label: "修改密码", color: "warning" },
      { value: "verify-mfa", label: "验证 MFA", color: "info" },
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
