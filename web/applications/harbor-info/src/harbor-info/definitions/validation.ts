import { securityBooleanFields, securityFields } from "./constants";
import type { SecurityField, SecurityPatch, SecurityValues } from "./types";

export function validateSecurity(values: SecurityValues): void {
  for (const field of securityFields) {
    const value = values[field.key];
    if (
      typeof value !== "number" ||
      !Number.isSafeInteger(value) ||
      value < field.min ||
      value > field.max
    )
      throw new Error(`${field.label}必须是 ${field.min} 到 ${field.max} 之间的整数`);
  }
  for (const toggle of securityBooleanFields) {
    if (typeof values[toggle.key] !== "boolean") {
      throw new Error(`${toggle.label}开关状态无效`);
    }
  }
  if (values.passwordMinLength > values.passwordMaxLength)
    throw new Error("密码最小长度不能大于最大长度");
  if (
    !values.passwordLoginEnabled &&
    (!values.webPasswordlessEnabled || (!values.cibaLoginEnabled && !values.passkeyLoginEnabled))
  ) {
    throw new Error("关闭密码登录前必须启用 Web 无密码开关并至少保留一种无密码方式");
  }
}

export function changedSecurityFields(
  initial: SecurityValues,
  draft: SecurityValues,
  editableFields: readonly SecurityField[],
): SecurityPatch {
  validateSecurity(draft);
  const patch: Record<string, boolean | number> = {};
  for (const field of editableFields) {
    if (draft[field] !== initial[field]) {
      patch[field] = draft[field];
    }
  }
  return patch as SecurityPatch;
}
