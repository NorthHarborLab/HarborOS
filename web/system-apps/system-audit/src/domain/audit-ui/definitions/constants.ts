import type { DesktopAuditFilters } from "@mistyberry/desktop-sdk";

export const PAGE_SIZE = 20;
export const MAX_EXPORT_HISTORY = 100;

export const categoryLabels: Record<NonNullable<DesktopAuditFilters["category"]>, string> = {
  authorization: "授权",
  login: "登录",
  operation: "操作",
  sensitive: "敏感操作",
};

export const outcomeLabels: Record<NonNullable<DesktopAuditFilters["outcome"]>, string> = {
  Denied: "已拒绝",
  Failed: "失败",
  Succeeded: "成功",
};

export const auditFieldLabels = {
  actorId: "操作人 ID",
  actorName: "操作人",
  authorizationDecisionId: "授权决策 ID",
  category: "类别",
  changedFields: "变更字段",
  correlationId: "关联 ID",
  errorCode: "错误代码",
  eventId: "事件 ID",
  initiator: "发起方",
  occurredAtUtc: "发生时间",
  operation: "操作",
  outcome: "结果",
  reason: "原因",
  receivedAtUtc: "接收时间",
  sourceService: "来源服务",
  targetId: "目标 ID",
  targetResource: "目标资源",
} as const;
